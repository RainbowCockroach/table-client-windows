namespace Table.Core.Transfer;

/// <summary>A transfer attempt that failed for a reason the runner has already classified.</summary>
public sealed class TransferFailedException : Exception
{
    public TransferFailedException(string message, bool permanent, Exception? inner = null)
        : base(message, inner)
    {
        IsPermanent = permanent;
    }

    public bool IsPermanent { get; }

    public static TransferFailedException Permanent(string message, Exception? inner = null) => new(message, true, inner);

    public static TransferFailedException Retryable(string message, Exception? inner = null) => new(message, false, inner);
}
