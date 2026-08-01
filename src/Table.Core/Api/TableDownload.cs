using System.Net.Http.Headers;

namespace Table.Core.Api;

/// <summary>An open download body plus the two values the verify step needs (conformance rule 6).</summary>
public sealed class TableDownload : IDisposable
{
    private readonly HttpResponseMessage _response;

    internal TableDownload(HttpResponseMessage response, Stream content, long rangeStart, long totalSize, string sha256)
    {
        _response = response;
        Content = content;
        RangeStart = rangeStart;
        TotalSize = totalSize;
        Sha256 = sha256;
    }

    public Stream Content { get; }

    /// <summary>First byte of the file this body starts at; non-zero for a resumed (206) response.</summary>
    public long RangeStart { get; }

    /// <summary>Size of the whole file, not of this response body.</summary>
    public long TotalSize { get; }

    /// <summary>Server's <c>X-Checksum-SHA256</c> over the complete file.</summary>
    public string Sha256 { get; }

    public string? FileName => _response.Content.Headers.ContentDisposition?.FileNameStar
        ?? _response.Content.Headers.ContentDisposition?.FileName?.Trim('"');

    public void Dispose()
    {
        Content.Dispose();
        _response.Dispose();
    }

    internal static long ResolveTotalSize(HttpResponseMessage response, long rangeStart)
    {
        ContentRangeHeaderValue? range = response.Content.Headers.ContentRange;
        if (range?.Length is { } total)
        {
            return total;
        }

        long? length = response.Content.Headers.ContentLength;
        return length is null ? -1 : rangeStart + length.Value;
    }
}
