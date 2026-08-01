namespace Table.Core.Api;

/// <summary>Everything <see cref="TableClient"/> needs: where the server is, the shared key, and the two timeouts.</summary>
public sealed class TableClientOptions
{
    public required string HostUrl { get; init; }

    public required string ApiKey { get; init; }

    /// <summary>Conformance rule 13: a plain <c>http://</c> host is refused unless the user says otherwise.</summary>
    public bool AllowInsecureHttp { get; init; }

    /// <summary>Deadline for the small JSON calls only — transfers use <see cref="TransferIdleTimeout"/> instead.</summary>
    public TimeSpan RequestTimeout { get; init; } = TimeSpan.FromSeconds(30);

    /// <summary>How long a transfer may make no progress before it fails retryably (there is no overall transfer deadline).</summary>
    public TimeSpan TransferIdleTimeout { get; init; } = TimeSpan.FromSeconds(60);
}
