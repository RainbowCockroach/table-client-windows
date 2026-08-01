using System.Net;
using System.Security.Cryptography;
using Table.Core.Api;
using Table.Core.Crypto;
using Table.Core.Net;

namespace Table.Core.Transfer;

/// <summary>One download attempt, in the order conformance rules 4–11 require: temp file → verify → flush → ack → publish.</summary>
internal sealed class DownloadRunner
{
    private const int BufferSize = 1 << 20;

    private readonly TableClient _client;
    private readonly TransferStore _store;
    private readonly TransferOptions _options;
    private readonly Action<TransferItem> _report;

    public DownloadRunner(TableClient client, TransferStore store, TransferOptions options, Action<TransferItem> report)
    {
        _client = client;
        _store = store;
        _options = options;
        _report = report;
    }

    public async Task RunAsync(TransferItem item, CancellationToken cancellationToken)
    {
        var fileId = item.FileId ?? throw new InvalidOperationException("Download item has no file id.");
        var expectedHash = item.Sha256 ?? throw new InvalidOperationException("Download item has no expected hash.");

        var haveBytes = PartialLength(item);
        if (haveBytes > item.Size)
        {
            File.Delete(item.TempPath);
            haveBytes = 0;
        }

        item.BytesTransferred = haveBytes;
        _report(item);

        var digest = haveBytes < item.Size
            ? await FetchAsync(item, fileId, haveBytes, cancellationToken).ConfigureAwait(false)
            : await Sha256Hash.ComputeFileAsync(item.TempPath, cancellationToken).ConfigureAwait(false);

        item.State = TransferState.Verifying;
        _report(item);
        Verify(item, expectedHash, digest);

        await AckAsync(item, fileId, digest, cancellationToken).ConfigureAwait(false);
        Publish(item);
    }

    private long PartialLength(TransferItem item)
    {
        var info = new FileInfo(item.TempPath);
        return info.Exists ? info.Length : 0;
    }

    /// <summary>Streams the remaining bytes into the temp file, returning the digest of the complete local copy.</summary>
    private async Task<string> FetchAsync(TransferItem item, string fileId, long from, CancellationToken cancellationToken)
    {
        using var watchdog = new InactivityWatchdog(_client.TransferIdleTimeout, _options.TimeProvider);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, watchdog.Token);

        using var download = await OpenAsync(fileId, from, linked.Token).ConfigureAwait(false);
        if (download.TotalSize >= 0 && download.TotalSize != item.Size)
        {
            throw TransferFailedException.Permanent($"Server reports {download.TotalSize} bytes for '{item.Name}', the listing said {item.Size}.");
        }

        if (download.RangeStart != from)
        {
            // A server that ignored the Range header restarts the file; the partial bytes must go rather than be appended to.
            File.Delete(item.TempPath);
            from = 0;
        }

        using var hash = await Sha256Hash.CreateFromFilePrefixAsync(item.TempPath, from, cancellationToken).ConfigureAwait(false);
        var written = await AppendBodyAsync(item, download, from, hash, watchdog, linked.Token, cancellationToken).ConfigureAwait(false);

        if (written != item.Size)
        {
            throw TransferFailedException.Retryable($"Stream ended at {written} of {item.Size} bytes; resuming with Range.");
        }

        return Sha256Hash.ToHex(hash.GetHashAndReset());
    }

    private async Task<TableDownload> OpenAsync(string fileId, long from, CancellationToken cancellationToken)
    {
        try
        {
            return await _client.OpenDownloadAsync(fileId, from, cancellationToken).ConfigureAwait(false);
        }
        catch (TableApiException e) when (e.Status is HttpStatusCode.NotFound or HttpStatusCode.Gone)
        {
            throw TransferFailedException.Permanent("The file is no longer on the server.", e);
        }
        catch (TableApiException e) when (e.Status == HttpStatusCode.RequestedRangeNotSatisfiable)
        {
            // Live relay (root DESIGN §2): the uploader has not committed this far yet.
            throw TransferFailedException.Retryable("Requested range is beyond the bytes the server has; waiting for the uploader.", e);
        }
    }

    private async Task<long> AppendBodyAsync(
        TransferItem item,
        TableDownload download,
        long from,
        IncrementalHash hash,
        InactivityWatchdog watchdog,
        CancellationToken linkedToken,
        CancellationToken cancellationToken)
    {
        var written = from;
        var buffer = new byte[BufferSize];

        await using (var temp = new FileStream(item.TempPath, FileMode.OpenOrCreate, FileAccess.Write, FileShare.Read, BufferSize, useAsync: true))
        {
            temp.SetLength(from);
            temp.Seek(from, SeekOrigin.Begin);

            try
            {
                while (written < item.Size)
                {
                    var read = await download.Content.ReadAsync(buffer, linkedToken).ConfigureAwait(false);
                    if (read == 0)
                    {
                        break;
                    }

                    watchdog.RecordProgress();
                    await temp.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
                    hash.AppendData(buffer, 0, read);
                    written += read;
                    item.BytesTransferred = written;
                    _report(item);
                }
            }
            catch (Exception e) when (e is IOException or HttpRequestException or OperationCanceledException && !cancellationToken.IsCancellationRequested)
            {
                // Keep the bytes that did arrive: the next attempt resumes from them (conformance rule 5).
                await temp.FlushAsync(CancellationToken.None).ConfigureAwait(false);
                var reason = watchdog.TimedOut
                    ? $"No download progress for {_client.TransferIdleTimeout.TotalSeconds:0}s."
                    : "Download stream failed; resuming with Range.";
                throw TransferFailedException.Retryable(reason, e);
            }

            // Conformance rule 7: on disk before the ack, not merely in the OS cache.
            temp.Flush(flushToDisk: true);
        }

        return written;
    }

    /// <summary>Conformance rule 6: byte count and SHA-256, both over the complete local file.</summary>
    private void Verify(TransferItem item, string expectedHash, string digest)
    {
        var actualLength = new FileInfo(item.TempPath).Length;
        if (actualLength != item.Size || !digest.Equals(expectedHash, StringComparison.OrdinalIgnoreCase))
        {
            File.Delete(item.TempPath);
            item.BytesTransferred = 0;
            throw TransferFailedException.Retryable(
                actualLength != item.Size
                    ? $"Local copy is {actualLength} bytes, expected {item.Size}."
                    : "Local copy failed the SHA-256 check; re-downloading.");
        }
    }

    private async Task AckAsync(TransferItem item, string fileId, string digest, CancellationToken cancellationToken)
    {
        var result = await _client.AckAsync(fileId, digest, cancellationToken).ConfigureAwait(false);
        if (result == AckResult.HashMismatch)
        {
            // Conformance rule 10: the server's copy disagrees with ours, so ours is the one to throw away.
            File.Delete(item.TempPath);
            item.BytesTransferred = 0;
            throw TransferFailedException.Retryable("Server rejected the acked hash; re-downloading.");
        }
    }

    /// <summary>Conformance rule 11: publish only after the ack, and only by moving the verified temp file.</summary>
    private void Publish(TransferItem item)
    {
        var directory = _options.DownloadsDirectory ?? LocalPaths.Downloads();
        Directory.CreateDirectory(directory);
        var destination = LocalPaths.UniquePathIn(directory, item.Name);

        try
        {
            File.Move(item.TempPath, destination);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw TransferFailedException.Retryable($"Could not move the verified file into {directory}.", e);
        }

        item.PublishedPath = destination;
    }
}
