using System.Net;
using Table.Core.Api;
using Table.Core.Crypto;
using Table.Core.Net;

namespace Table.Core.Transfer;

/// <summary>One upload attempt: resolve the session, resolve the committed offset, send from there. Retries are the queue's job.</summary>
internal sealed class UploadRunner
{
    private readonly TableClient _client;
    private readonly TransferStore _store;
    private readonly TransferOptions _options;
    private readonly Action<TransferItem> _report;

    public UploadRunner(TableClient client, TransferStore store, TransferOptions options, Action<TransferItem> report)
    {
        _client = client;
        _store = store;
        _options = options;
        _report = report;
    }

    public async Task RunAsync(TransferItem item, CancellationToken cancellationToken)
    {
        var source = new FileInfo(item.SourcePath ?? throw new InvalidOperationException("Upload item has no source path."));
        if (!source.Exists)
        {
            throw TransferFailedException.Permanent($"Source file is gone: {source.FullName}");
        }

        await DeclareAsync(item, source, cancellationToken).ConfigureAwait(false);

        var offset = await ResolveOffsetAsync(item, cancellationToken).ConfigureAwait(false);
        item.BytesTransferred = offset;
        _report(item);

        await SendFromAsync(item, source, offset, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Conformance rule 1: size and SHA-256 are computed over the source before the session exists.</summary>
    private async Task DeclareAsync(TransferItem item, FileInfo source, CancellationToken cancellationToken)
    {
        if (item.Sha256 is not null && item.Size == source.Length)
        {
            return;
        }

        if (item.FileId is not null)
        {
            await AbortSessionAsync(item, cancellationToken).ConfigureAwait(false);
        }

        item.Size = source.Length;
        item.Sha256 = await Sha256Hash.ComputeFileAsync(source.FullName, cancellationToken).ConfigureAwait(false);
        _store.Save(item);
    }

    private async Task<long> ResolveOffsetAsync(TransferItem item, CancellationToken cancellationToken)
    {
        if (item.FileId is null)
        {
            item.FileId = await _client.CreateUploadAsync(item.Name, item.Size, item.Sha256!, cancellationToken).ConfigureAwait(false);
            _store.Save(item);
            return 0;
        }

        try
        {
            return await _client.GetUploadOffsetAsync(item.FileId, cancellationToken).ConfigureAwait(false);
        }
        catch (TableApiException e) when (e.Status == HttpStatusCode.NotFound)
        {
            if (await IsAlreadyFinalizedAsync(item, cancellationToken).ConfigureAwait(false))
            {
                return item.Size;
            }

            item.FileId = null;
            _store.Save(item);
            throw TransferFailedException.Retryable("Upload session is gone; a new one will be created.", e);
        }
    }

    /// <summary>A session that finalized while the reply was lost looks identical to a dead one — the listing tells them apart.</summary>
    private async Task<bool> IsAlreadyFinalizedAsync(TransferItem item, CancellationToken cancellationToken)
    {
        try
        {
            var files = await _client.ListFilesAsync(cancellationToken).ConfigureAwait(false);
            return files.Any(f => f.Id == item.FileId && f.State == TableFileState.Available);
        }
        catch (Exception e) when (e is TableApiException or HttpRequestException or TimeoutException or IOException)
        {
            return false;
        }
    }

    private async Task SendFromAsync(TransferItem item, FileInfo source, long offset, CancellationToken cancellationToken)
    {
        if (offset >= item.Size)
        {
            return;
        }

        using var watchdog = new InactivityWatchdog(_client.TransferIdleTimeout, _options.TimeProvider);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, watchdog.Token);

        await using var file = new FileStream(source.FullName, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 20, useAsync: true);
        file.Seek(offset, SeekOrigin.Begin);

        var sent = offset;
        await using var body = new ProgressStream(file, read =>
        {
            watchdog.RecordProgress();
            sent += read;
            item.BytesTransferred = sent;
            _report(item);
        });

        try
        {
            var result = await _client
                .AppendUploadAsync(item.FileId!, offset, body, item.Size - offset, linked.Token)
                .ConfigureAwait(false);

            item.BytesTransferred = result.Offset;
            if (!result.Finalized)
            {
                throw TransferFailedException.Retryable($"Server committed {result.Offset} of {item.Size} bytes.");
            }
        }
        catch (TableApiException e) when (e.Status == HttpStatusCode.UnprocessableContent)
        {
            // Conformance rule 3: the server destroyed the session, so the retry needs a new one and a fresh hash.
            item.FileId = null;
            item.Sha256 = null;
            _store.Save(item);
            throw TransferFailedException.Retryable("Server rejected the finalize hash; retrying with a new session.", e);
        }
        catch (TableApiException e) when (e.Status is HttpStatusCode.Conflict or HttpStatusCode.NotFound)
        {
            throw TransferFailedException.Retryable($"Upload rejected ({(int)e.Status}); resuming from the server's offset.", e);
        }
        catch (OperationCanceledException e) when (watchdog.TimedOut && !cancellationToken.IsCancellationRequested)
        {
            throw TransferFailedException.Retryable($"No upload progress for {_client.TransferIdleTimeout.TotalSeconds:0}s.", e);
        }
    }

    private async Task AbortSessionAsync(TransferItem item, CancellationToken cancellationToken)
    {
        try
        {
            await _client.AbortUploadAsync(item.FileId!, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception e) when (e is TableApiException or HttpRequestException or TimeoutException or IOException)
        {
        }

        item.FileId = null;
    }
}
