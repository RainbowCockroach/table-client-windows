using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;

namespace Table.Core.Api;

/// <summary>Typed wrapper over the table HTTP API (<c>table-server/openapi.yaml</c>); the one place the bearer key is attached.</summary>
public sealed class TableClient : IDisposable
{
    private const string OffsetHeader = "Upload-Offset";
    private const string ChecksumHeader = "X-Checksum-SHA256";
    private const string UploadContentType = "application/offset+octet-stream";

    private readonly HttpClient _http;
    private readonly TimeSpan _requestTimeout;

    public TableClient(TableClientOptions options, HttpMessageHandler? handler = null)
    {
        BaseAddress = ParseHostUrl(options.HostUrl, options.AllowInsecureHttp);
        _requestTimeout = options.RequestTimeout;
        TransferIdleTimeout = options.TransferIdleTimeout;

        _http = handler is null ? new HttpClient() : new HttpClient(handler, disposeHandler: false);
        _http.BaseAddress = BaseAddress;

        // Conformance rule 12: the key is attached here and nowhere else.
        _http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", options.ApiKey);

        // A 4 GB transfer must not race a stopwatch; the inactivity watchdog is the deadline instead (client DESIGN §2).
        _http.Timeout = Timeout.InfiniteTimeSpan;
    }

    public Uri BaseAddress { get; }

    public TimeSpan TransferIdleTimeout { get; }

    /// <summary>Normalizes a user-typed host and enforces conformance rule 13.</summary>
    public static Uri ParseHostUrl(string hostUrl, bool allowInsecureHttp)
    {
        var trimmed = hostUrl.Trim();
        if (trimmed.Length == 0)
        {
            throw new ArgumentException("Host URL is empty.", nameof(hostUrl));
        }

        if (!trimmed.Contains("://", StringComparison.Ordinal))
        {
            trimmed = "https://" + trimmed;
        }

        if (!Uri.TryCreate(trimmed, UriKind.Absolute, out var uri))
        {
            throw new ArgumentException($"'{hostUrl}' is not a valid URL.", nameof(hostUrl));
        }

        if (uri.Scheme == Uri.UriSchemeHttp && !allowInsecureHttp)
        {
            throw new ArgumentException("Plain http:// hosts are refused unless insecure hosts are explicitly allowed.", nameof(hostUrl));
        }

        if (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps)
        {
            throw new ArgumentException($"Unsupported URL scheme '{uri.Scheme}'.", nameof(hostUrl));
        }

        return uri.AbsolutePath.EndsWith('/') ? uri : new Uri(uri + "/");
    }

    public async Task<IReadOnlyList<TableFile>> ListFilesAsync(CancellationToken cancellationToken = default)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, "files");
        using var response = await SendAsync(request, HttpCompletionOption.ResponseContentRead, _requestTimeout, cancellationToken).ConfigureAwait(false);
        await ThrowUnlessAsync(response, cancellationToken, HttpStatusCode.OK).ConfigureAwait(false);

        var files = await response.Content
            .ReadFromJsonAsync<List<TableFile>>(TableJson.Options, cancellationToken)
            .ConfigureAwait(false);
        return files ?? [];
    }

    public async Task<string> CreateUploadAsync(string name, long size, string sha256, CancellationToken cancellationToken = default)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "uploads")
        {
            Content = JsonContent.Create(new UploadCreateRequest(name, size, sha256), options: TableJson.Options),
        };
        using var response = await SendAsync(request, HttpCompletionOption.ResponseContentRead, _requestTimeout, cancellationToken).ConfigureAwait(false);
        await ThrowUnlessAsync(response, cancellationToken, HttpStatusCode.Created).ConfigureAwait(false);

        var created = await response.Content
            .ReadFromJsonAsync<UploadCreatedResponse>(TableJson.Options, cancellationToken)
            .ConfigureAwait(false);
        return created?.Id ?? throw new TableApiException(response.StatusCode, "Upload session response had no id.");
    }

    /// <summary>The server's committed offset — conformance rule 2 resumes from this, never from a locally guessed one.</summary>
    public async Task<long> GetUploadOffsetAsync(string uploadId, CancellationToken cancellationToken = default)
    {
        using var request = new HttpRequestMessage(HttpMethod.Head, $"uploads/{uploadId}");
        using var response = await SendAsync(request, HttpCompletionOption.ResponseContentRead, _requestTimeout, cancellationToken).ConfigureAwait(false);
        await ThrowUnlessAsync(response, cancellationToken, HttpStatusCode.OK).ConfigureAwait(false);

        return ReadOffsetHeader(response)
            ?? throw new TableApiException(response.StatusCode, "HEAD /uploads response had no Upload-Offset header.");
    }

    public async Task<UploadAppendResult> AppendUploadAsync(
        string uploadId,
        long offset,
        Stream body,
        long? contentLength,
        CancellationToken cancellationToken = default)
    {
        using var request = new HttpRequestMessage(HttpMethod.Patch, $"uploads/{uploadId}");
        var content = new StreamContent(body);
        content.Headers.ContentType = new MediaTypeHeaderValue(UploadContentType);
        if (contentLength is { } length)
        {
            content.Headers.ContentLength = length;
        }

        request.Content = content;
        request.Headers.TryAddWithoutValidation(OffsetHeader, offset.ToString());

        using var response = await SendAsync(request, HttpCompletionOption.ResponseContentRead, timeout: null, cancellationToken).ConfigureAwait(false);

        if (response.StatusCode == HttpStatusCode.OK)
        {
            var file = await response.Content
                .ReadFromJsonAsync<TableFile>(TableJson.Options, cancellationToken)
                .ConfigureAwait(false);
            return file is null
                ? throw new TableApiException(response.StatusCode, "Finalizing PATCH returned no file object.")
                : new UploadAppendResult(file.Size, file);
        }

        if (response.StatusCode == HttpStatusCode.NoContent)
        {
            var committed = ReadOffsetHeader(response)
                ?? throw new TableApiException(response.StatusCode, "PATCH /uploads response had no Upload-Offset header.");
            return new UploadAppendResult(committed, null);
        }

        await ThrowUnlessAsync(response, cancellationToken).ConfigureAwait(false);
        throw new TableApiException(response.StatusCode, $"Unexpected status {(int)response.StatusCode} from PATCH /uploads.");
    }

    public async Task AbortUploadAsync(string uploadId, CancellationToken cancellationToken = default)
    {
        using var request = new HttpRequestMessage(HttpMethod.Delete, $"uploads/{uploadId}");
        using var response = await SendAsync(request, HttpCompletionOption.ResponseContentRead, _requestTimeout, cancellationToken).ConfigureAwait(false);
        await ThrowUnlessAsync(response, cancellationToken, HttpStatusCode.NoContent, HttpStatusCode.NotFound).ConfigureAwait(false);
    }

    /// <summary>Opens the body for reading; <paramref name="rangeStart"/> &gt; 0 resumes from a partial temp file (conformance rule 5).</summary>
    public async Task<TableDownload> OpenDownloadAsync(string fileId, long rangeStart = 0, CancellationToken cancellationToken = default)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, $"files/{fileId}");
        if (rangeStart > 0)
        {
            request.Headers.Range = new RangeHeaderValue(rangeStart, null);
        }

        HttpResponseMessage response;
        try
        {
            response = await SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout: null, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            request.Dispose();
        }

        try
        {
            await ThrowUnlessAsync(response, cancellationToken, HttpStatusCode.OK, HttpStatusCode.PartialContent).ConfigureAwait(false);

            var checksum = response.Headers.TryGetValues(ChecksumHeader, out var values)
                ? values.FirstOrDefault()
                : null;
            if (string.IsNullOrEmpty(checksum))
            {
                throw new TableApiException(response.StatusCode, $"Download response had no {ChecksumHeader} header.");
            }

            var start = response.StatusCode == HttpStatusCode.PartialContent ? rangeStart : 0;
            var total = TableDownload.ResolveTotalSize(response, start);
            var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
            return new TableDownload(response, stream, start, total, checksum);
        }
        catch
        {
            response.Dispose();
            throw;
        }
    }

    /// <summary>Conformance rule 8 — call only with a complete, verified, flushed local copy.</summary>
    public async Task<AckResult> AckAsync(string fileId, string sha256, CancellationToken cancellationToken = default)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, $"files/{fileId}/ack")
        {
            Content = JsonContent.Create(new AckRequest(sha256), options: TableJson.Options),
        };
        using var response = await SendAsync(request, HttpCompletionOption.ResponseContentRead, _requestTimeout, cancellationToken).ConfigureAwait(false);

        return response.StatusCode switch
        {
            HttpStatusCode.NoContent => AckResult.Deleted,
            HttpStatusCode.NotFound or HttpStatusCode.Gone => AckResult.AlreadyGone,
            HttpStatusCode.Conflict => AckResult.HashMismatch,
            _ => throw await BuildExceptionAsync(response, cancellationToken).ConfigureAwait(false),
        };
    }

    public async Task DeleteFileAsync(string fileId, CancellationToken cancellationToken = default)
    {
        using var request = new HttpRequestMessage(HttpMethod.Delete, $"files/{fileId}");
        using var response = await SendAsync(request, HttpCompletionOption.ResponseContentRead, _requestTimeout, cancellationToken).ConfigureAwait(false);
        await ThrowUnlessAsync(response, cancellationToken, HttpStatusCode.NoContent, HttpStatusCode.NotFound, HttpStatusCode.Gone).ConfigureAwait(false);
    }

    public void Dispose() => _http.Dispose();

    private async Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request,
        HttpCompletionOption completionOption,
        TimeSpan? timeout,
        CancellationToken cancellationToken)
    {
        if (timeout is null)
        {
            return await _http.SendAsync(request, completionOption, cancellationToken).ConfigureAwait(false);
        }

        using var timeoutSource = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutSource.CancelAfter(timeout.Value);
        try
        {
            return await _http.SendAsync(request, completionOption, timeoutSource.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new TimeoutException($"{request.Method} {request.RequestUri} timed out after {timeout.Value.TotalSeconds:0}s.");
        }
    }

    private static long? ReadOffsetHeader(HttpResponseMessage response)
    {
        if (response.Headers.TryGetValues(OffsetHeader, out var values)
            && long.TryParse(values.FirstOrDefault(), out var offset))
        {
            return offset;
        }

        return null;
    }

    private static async Task ThrowUnlessAsync(
        HttpResponseMessage response,
        CancellationToken cancellationToken,
        params HttpStatusCode[] accepted)
    {
        if (accepted.Contains(response.StatusCode))
        {
            return;
        }

        throw await BuildExceptionAsync(response, cancellationToken).ConfigureAwait(false);
    }

    private static async Task<TableApiException> BuildExceptionAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        var message = await ReadErrorMessageAsync(response, cancellationToken).ConfigureAwait(false);
        return new TableApiException(
            response.StatusCode,
            $"{(int)response.StatusCode} {response.ReasonPhrase}: {message}",
            ReadOffsetHeader(response));
    }

    private static async Task<string> ReadErrorMessageAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        try
        {
            var body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            if (string.IsNullOrWhiteSpace(body))
            {
                return "(no body)";
            }

            return JsonSerializer.Deserialize<ErrorResponse>(body, TableJson.Options)?.Error ?? body.Trim();
        }
        catch (Exception e) when (e is JsonException or HttpRequestException or IOException)
        {
            return "(unreadable body)";
        }
    }
}
