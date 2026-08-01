namespace Table.Core.Transfer;

/// <summary>Queue tuning and the two directories the queue writes to.</summary>
public sealed class TransferOptions
{
    public string StateDirectory { get; init; } = LocalPaths.DefaultStateDirectory;

    /// <summary>Where verified downloads are published; defaults to the real Downloads folder at first use.</summary>
    public string? DownloadsDirectory { get; init; }

    public int WorkersPerDirection { get; init; } = 2;

    /// <summary>Attempts before a retryable failure stops retrying itself and waits for the user.</summary>
    public int MaxAttempts { get; init; } = 5;

    public TimeSpan RetryBaseDelay { get; init; } = TimeSpan.FromSeconds(1);

    public TimeSpan RetryMaxDelay { get; init; } = TimeSpan.FromSeconds(30);

    public TimeProvider TimeProvider { get; init; } = TimeProvider.System;
}
