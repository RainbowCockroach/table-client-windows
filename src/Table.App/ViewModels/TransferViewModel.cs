using Table.Core.Transfer;

namespace Table.App.ViewModels;

/// <summary>One row of the transfer queue. The item is mutated by a worker thread; <see cref="Refresh"/> is only ever called on the UI thread.</summary>
public sealed class TransferViewModel : ObservableObject
{
    public TransferViewModel(TransferItem item) => Item = item;

    public TransferItem Item { get; }

    public string Name => Item.Name;

    public string Direction => Item.Direction == TransferDirection.Upload ? "Upload" : "Download";

    public double Progress => Item.Size <= 0 ? 0 : Item.BytesTransferred * 100.0 / Item.Size;

    public bool IsRunning => Item.State is TransferState.Running or TransferState.Verifying;

    public bool IsFinished => Item.IsTerminal;

    public bool HasFailed => Item.State is TransferState.FailedRetryable or TransferState.FailedPermanent;

    public bool CanRetry => Item.State == TransferState.FailedRetryable;

    public string Detail => Item.State switch
    {
        TransferState.Queued when Item.Attempt > 0 => $"retrying — {Item.Error}",
        TransferState.Queued => "queued",
        TransferState.Running => $"{Display.Bytes(Item.BytesTransferred)} of {Display.Bytes(Item.Size)} · {Display.Percent(Item.BytesTransferred, Item.Size)}",
        TransferState.Verifying => "verifying",
        TransferState.Done when Item.Direction == TransferDirection.Upload => "on the table",
        TransferState.Done => $"saved to {Item.PublishedPath}",
        _ => Item.Error ?? "failed",
    };

    public void Refresh() => Raise(string.Empty);
}
