using System.Collections.ObjectModel;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Table.App.Services;
using Table.Core.Api;
using Table.Core.Transfer;

namespace Table.App.ViewModels;

/// <summary>The main screen: the server listing on a poll, the transfer queue on its events.</summary>
public sealed class MainViewModel : ObservableObject
{
    private static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(5);

    private readonly AppSession _session;
    private readonly DispatcherQueue _dispatcher = DispatcherQueue.GetForCurrentThread();
    private readonly DispatcherTimer _poll = new();
    private readonly Dictionary<string, TransferViewModel> _transfers = new(StringComparer.Ordinal);

    private bool _windowVisible = true;
    private bool _refreshing;
    private string? _statusMessage;

    public MainViewModel(AppSession session)
    {
        _session = session;
        _session.ConnectionChanged += async (_, _) => await ReloadAsync();
        _session.TransferChanged += OnTransferChanged;

        _poll.Interval = PollInterval;
        _poll.Tick += async (_, _) => await RefreshAsync();

        Files.CollectionChanged += (_, _) => Raise(nameof(HasFiles));
        Transfers.CollectionChanged += (_, _) => Raise(nameof(HasTransfers));
    }

    /// <summary>A transfer changed state, on the UI thread; progress ticks do not raise it.</summary>
    public event EventHandler<TransferViewModel>? TransferStateChanged;

    public ObservableCollection<RemoteFileViewModel> Files { get; } = [];

    public ObservableCollection<TransferViewModel> Transfers { get; } = [];

    public bool HasFiles => Files.Count > 0;

    public bool HasTransfers => Transfers.Count > 0;

    public int ActiveTransferCount => Transfers.Count(t => !t.IsFinished);

    public bool IsConfigured => _session.IsConfigured;

    public string? StatusMessage
    {
        get => _statusMessage;
        private set
        {
            if (Set(ref _statusMessage, value))
            {
                Raise(nameof(HasStatus));
            }
        }
    }

    public bool HasStatus => StatusMessage is not null;

    /// <summary>Shows the listing and re-queues whatever a previous run left behind (conformance rule 14).</summary>
    public async Task ReloadAsync()
    {
        Raise(nameof(IsConfigured));
        await RefreshAsync();
        _poll.Start();

        if (_session.Queue is { } queue)
        {
            try
            {
                await queue.RecoverAsync();
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                StatusMessage = $"Could not read the interrupted transfers in {queue.TmpDirectory}: {e.Message}";
            }
        }
    }

    public async Task RefreshAsync()
    {
        if (_session.Client is not { } client)
        {
            Files.Clear();
            StatusMessage = _session.ConfigurationError;
            return;
        }

        if (_refreshing || !_windowVisible)
        {
            return;
        }

        _refreshing = true;
        try
        {
            Merge(await client.ListFilesAsync());
            StatusMessage = null;
        }
        catch (Exception e) when (e is TableApiException or HttpRequestException or TimeoutException or IOException)
        {
            StatusMessage = $"{client.BaseAddress.Host}: {e.Message}";
        }
        finally
        {
            _refreshing = false;
        }
    }

    /// <summary>Polling is a window-visible activity; a minimized or hidden window costs the server nothing.</summary>
    public async Task SetWindowVisibleAsync(bool visible)
    {
        _windowVisible = visible;
        if (visible)
        {
            await RefreshAsync();
        }
    }

    public void Note(string message) => StatusMessage = message;

    public async Task UploadAsync(IEnumerable<string> paths)
    {
        if (_session.Queue is not { } queue)
        {
            StatusMessage = _session.ConfigurationError;
            return;
        }

        foreach (var path in paths)
        {
            try
            {
                await queue.EnqueueUploadAsync(path);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                StatusMessage = $"Cannot upload {Path.GetFileName(path)}: {e.Message}";
            }
        }
    }

    public async Task DownloadAsync(RemoteFileViewModel file)
    {
        if (_session.Queue is not { } queue || IsDownloading(file.Id))
        {
            return;
        }

        await queue.EnqueueDownloadAsync(file.File);
    }

    public async Task DownloadAllAsync()
    {
        foreach (var file in Files.ToArray())
        {
            await DownloadAsync(file);
        }
    }

    public async Task DeleteAsync(RemoteFileViewModel file)
    {
        if (_session.Client is not { } client)
        {
            return;
        }

        try
        {
            await client.DeleteFileAsync(file.Id);
            Files.Remove(file);
        }
        catch (Exception e) when (e is TableApiException or HttpRequestException or TimeoutException or IOException)
        {
            StatusMessage = $"Could not remove {file.Name}: {e.Message}";
        }

        await RefreshAsync();
    }

    public async Task RetryAsync(TransferViewModel transfer)
    {
        if (_session.Queue is { } queue)
        {
            await queue.RetryAsync(transfer.Item);
        }
    }

    /// <summary>Retry by transfer id — what a failure notification carries. False when the queue no longer holds it, or holds it in a state a retry cannot help.</summary>
    public async Task<bool> RetryAsync(string transferId)
    {
        if (_session.Queue is not { } queue || !_transfers.TryGetValue(transferId, out var transfer))
        {
            return false;
        }

        return await queue.RetryAsync(transfer.Item);
    }

    public void ClearFinishedTransfers()
    {
        foreach (var transfer in Transfers.Where(t => t.IsFinished).ToArray())
        {
            Transfers.Remove(transfer);
            _transfers.Remove(transfer.Item.Id);
        }
    }

    private bool IsDownloading(string fileId) =>
        Transfers.Any(t => !t.IsFinished && t.Item.Direction == TransferDirection.Download && t.Item.FileId == fileId);

    private void OnTransferChanged(object? sender, TransferItem item) => _dispatcher.TryEnqueue(() => Apply(item));

    private void Apply(TransferItem item)
    {
        var appeared = !_transfers.TryGetValue(item.Id, out var transfer);
        if (appeared)
        {
            transfer = new TransferViewModel(item);
            _transfers[item.Id] = transfer;
            Transfers.Insert(0, transfer);
        }

        if (transfer!.Refresh() || appeared)
        {
            TransferStateChanged?.Invoke(this, transfer);
        }

        if (item.State == TransferState.Done)
        {
            _ = RefreshAsync();
        }
    }

    private void Merge(IReadOnlyList<TableFile> files)
    {
        var now = DateTimeOffset.UtcNow;
        for (var index = 0; index < files.Count; index++)
        {
            var file = files[index];
            var existing = Files.FirstOrDefault(f => f.Id == file.Id);
            if (existing is null)
            {
                Files.Insert(index, new RemoteFileViewModel(file, now));
                continue;
            }

            existing.Update(file, now);
            var at = Files.IndexOf(existing);
            if (at != index)
            {
                Files.Move(at, index);
            }
        }

        while (Files.Count > files.Count)
        {
            Files.RemoveAt(Files.Count - 1);
        }
    }
}
