namespace Table.Core.Transfer;

public enum TransferDirection
{
    Upload,
    Download,
}

public enum TransferState
{
    Queued,
    Running,
    Verifying,
    Done,

    /// <summary>Failed with a cause that a later attempt could survive; the partial bytes and the session are kept.</summary>
    FailedRetryable,

    /// <summary>Failed for a reason retrying cannot fix (source gone, file expired on the server).</summary>
    FailedPermanent,
}

/// <summary>One queued transfer. Mutated by the worker that owns it; readers see updates through <see cref="TransferQueue.TransferChanged"/>.</summary>
public sealed class TransferItem
{
    internal TransferItem(string id, TransferDirection direction, string name, long size, string tempPath)
    {
        Id = id;
        Direction = direction;
        Name = name;
        Size = size;
        TempPath = tempPath;
    }

    /// <summary>Local id — names the temp file and its sidecar, and is stable across restarts.</summary>
    public string Id { get; }

    public TransferDirection Direction { get; }

    public string Name { get; }

    public long Size { get; internal set; }

    /// <summary>Expected SHA-256; declared at session creation for uploads, taken from the listing for downloads.</summary>
    public string? Sha256 { get; internal set; }

    /// <summary>Server-side id — the upload session id and the file id are the same value (root DESIGN §2).</summary>
    public string? FileId { get; internal set; }

    public string? SourcePath { get; internal set; }

    public string TempPath { get; }

    /// <summary>Where the verified file ended up, once published (conformance rule 11).</summary>
    public string? PublishedPath { get; internal set; }

    public TransferState State { get; internal set; } = TransferState.Queued;

    public long BytesTransferred { get; internal set; }

    public int Attempt { get; internal set; }

    public string? Error { get; internal set; }

    public bool IsTerminal => State is TransferState.Done or TransferState.FailedRetryable or TransferState.FailedPermanent;
}
