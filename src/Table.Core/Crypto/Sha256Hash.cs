using System.Security.Cryptography;

namespace Table.Core.Crypto;

/// <summary>Streaming SHA-256 in the lowercase hex form the API uses.</summary>
public static class Sha256Hash
{
    private const int BufferSize = 1 << 20;

    /// <summary>Hashes a whole file; used before <c>POST /uploads</c> (conformance rule 1).</summary>
    public static Task<string> ComputeFileAsync(string path, CancellationToken cancellationToken = default)
        => ComputeFilePrefixAsync(path, long.MaxValue, cancellationToken);

    /// <summary>Hashes the first <paramref name="count"/> bytes — how a resumed download rebuilds the digest of its partial temp file.</summary>
    public static async Task<string> ComputeFilePrefixAsync(string path, long count, CancellationToken cancellationToken = default)
    {
        await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, BufferSize, useAsync: true);
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        await FeedAsync(hash, stream, count, cancellationToken).ConfigureAwait(false);
        return ToHex(hash.GetHashAndReset());
    }

    /// <summary>Resumes an incremental digest over an existing partial file so a resumed download never rehashes twice.</summary>
    public static async Task<IncrementalHash> CreateFromFilePrefixAsync(string path, long count, CancellationToken cancellationToken = default)
    {
        var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        if (count <= 0)
        {
            return hash;
        }

        try
        {
            await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, BufferSize, useAsync: true);
            await FeedAsync(hash, stream, count, cancellationToken).ConfigureAwait(false);
            return hash;
        }
        catch
        {
            hash.Dispose();
            throw;
        }
    }

    public static string ToHex(ReadOnlySpan<byte> digest) => Convert.ToHexStringLower(digest);

    private static async Task FeedAsync(IncrementalHash hash, Stream stream, long count, CancellationToken cancellationToken)
    {
        var buffer = new byte[BufferSize];
        long remaining = count;
        while (remaining > 0)
        {
            var want = (int)Math.Min(buffer.Length, remaining);
            var read = await stream.ReadAsync(buffer.AsMemory(0, want), cancellationToken).ConfigureAwait(false);
            if (read == 0)
            {
                break;
            }

            hash.AppendData(buffer, 0, read);
            remaining -= read;
        }
    }
}
