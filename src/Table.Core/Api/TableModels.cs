using System.Text.Json;
using System.Text.Json.Serialization;

namespace Table.Core.Api;

/// <summary>Lifecycle state of a file on the server.</summary>
public enum TableFileState
{
    Uploading,
    Available,
}

/// <summary>A file as reported by <c>GET /files</c> or a finalizing <c>PATCH</c>.</summary>
public sealed record TableFile
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    public required long Size { get; init; }
    public required string Sha256 { get; init; }
    public required TableFileState State { get; init; }
    public required long BytesReceived { get; init; }
    public DateTimeOffset? UploadedAt { get; init; }
    public DateTimeOffset? ExpiresAt { get; init; }
}

/// <summary>Outcome of a <c>PATCH /uploads/{id}</c>: either a new offset or the finalized file.</summary>
public sealed record UploadAppendResult(long Offset, TableFile? File)
{
    public bool Finalized => File is not null;
}

/// <summary>Outcome of <c>POST /files/{id}/ack</c>, mapped to the three client behaviours in conformance rules 8–10.</summary>
public enum AckResult
{
    /// <summary>204 — hash matched, the server deleted the file.</summary>
    Deleted,

    /// <summary>404/410 — already gone; conformance rule 9 treats this as success.</summary>
    AlreadyGone,

    /// <summary>409 — the local copy is corrupt; conformance rule 10 says discard and re-download.</summary>
    HashMismatch,
}

internal sealed record UploadCreateRequest(string Name, long Size, string Sha256);

internal sealed record UploadCreatedResponse(string Id);

internal sealed record AckRequest(string Sha256);

internal sealed record ErrorResponse(string Error);

internal static class TableJson
{
    public static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.SnakeCaseLower) },
    };
}
