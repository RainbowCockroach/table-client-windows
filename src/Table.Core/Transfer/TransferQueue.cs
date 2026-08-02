using System.Collections.Concurrent;
using System.Threading.Channels;
using Table.Core.Api;

namespace Table.Core.Transfer;

/// <summary>In-memory queue over the durable sidecars: bounded channels, two workers per direction, exponential backoff (client DESIGN §3).</summary>
public sealed class TransferQueue : IAsyncDisposable
{
    private const int QueueCapacity = 1024;

    private readonly TransferOptions _options;
    private readonly TransferStore _store;
    private readonly UploadRunner _uploads;
    private readonly DownloadRunner _downloads;

    private readonly Channel<TransferItem> _uploadChannel = CreateChannel();
    private readonly Channel<TransferItem> _downloadChannel = CreateChannel();
    private readonly ConcurrentDictionary<string, TransferItem> _items = new();
    private readonly CancellationTokenSource _shutdown = new();
    private readonly List<Task> _workers = [];
    private readonly Lock _idleGate = new();

    private int _outstanding;
    private TaskCompletionSource _idle = CreatedCompleted();

    public TransferQueue(TableClient client, TransferOptions? options = null)
    {
        _options = options ?? new TransferOptions();
        _store = new TransferStore(_options.StateDirectory);

        void Report(TransferItem item) => TransferChanged?.Invoke(this, item);
        _uploads = new UploadRunner(client, _store, _options, Report);
        _downloads = new DownloadRunner(client, _store, _options, Report);
    }

    /// <summary>Raised on every state and progress change, from worker threads.</summary>
    public event EventHandler<TransferItem>? TransferChanged;

    public IReadOnlyCollection<TransferItem> Items => _items.Values.ToArray();

    public string TmpDirectory => _store.TmpDirectory;

    public void Start()
    {
        if (_workers.Count > 0)
        {
            return;
        }

        for (var i = 0; i < _options.WorkersPerDirection; i++)
        {
            _workers.Add(Task.Run(() => WorkAsync(_uploadChannel.Reader, _shutdown.Token)));
            _workers.Add(Task.Run(() => WorkAsync(_downloadChannel.Reader, _shutdown.Token)));
        }
    }

    public async Task<TransferItem> EnqueueUploadAsync(string sourcePath, CancellationToken cancellationToken = default)
    {
        var info = new FileInfo(sourcePath);
        if (!info.Exists)
        {
            throw new FileNotFoundException("Cannot upload a file that does not exist.", sourcePath);
        }

        var id = Guid.NewGuid().ToString("n");
        var item = new TransferItem(id, TransferDirection.Upload, info.Name, info.Length, _store.TempPathFor(id))
        {
            SourcePath = info.FullName,
        };

        _store.Save(item);
        return await AdmitAsync(item, cancellationToken).ConfigureAwait(false);
    }

    public async Task<TransferItem> EnqueueDownloadAsync(TableFile file, CancellationToken cancellationToken = default)
    {
        var id = Guid.NewGuid().ToString("n");
        var item = new TransferItem(id, TransferDirection.Download, file.Name, file.Size, _store.TempPathFor(id))
        {
            FileId = file.Id,
            Sha256 = file.Sha256,
        };

        _store.Save(item);
        return await AdmitAsync(item, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Re-queues everything a previous run left behind (conformance rule 14).</summary>
    public async Task<IReadOnlyList<TransferItem>> RecoverAsync(CancellationToken cancellationToken = default)
    {
        var recovered = new List<TransferItem>();
        foreach (var item in _store.Scan())
        {
            if (_items.ContainsKey(item.Id))
            {
                continue;
            }

            recovered.Add(await AdmitAsync(item, cancellationToken).ConfigureAwait(false));
        }

        return recovered;
    }

    /// <summary>Puts a transfer that ran out of attempts back in the queue; its sidecar and partial bytes make that a resume, not a restart (conformance rules 2 and 5).</summary>
    public async Task<bool> RetryAsync(TransferItem item, CancellationToken cancellationToken = default)
    {
        if (item.State != TransferState.FailedRetryable)
        {
            return false;
        }

        item.Attempt = 0;
        await AdmitAsync(item, cancellationToken).ConfigureAwait(false);
        return true;
    }

    /// <summary>Completes once nothing is running, queued, or waiting out a backoff.</summary>
    public Task WhenIdle()
    {
        lock (_idleGate)
        {
            return _idle.Task;
        }
    }

    public async ValueTask DisposeAsync()
    {
        await _shutdown.CancelAsync().ConfigureAwait(false);
        _uploadChannel.Writer.TryComplete();
        _downloadChannel.Writer.TryComplete();

        try
        {
            await Task.WhenAll(_workers).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
        }

        _shutdown.Dispose();
    }

    private static Channel<TransferItem> CreateChannel() =>
        Channel.CreateBounded<TransferItem>(new BoundedChannelOptions(QueueCapacity) { FullMode = BoundedChannelFullMode.Wait });

    private static TaskCompletionSource CreatedCompleted()
    {
        var source = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        source.SetResult();
        return source;
    }

    private async Task<TransferItem> AdmitAsync(TransferItem item, CancellationToken cancellationToken)
    {
        _items[item.Id] = item;

        lock (_idleGate)
        {
            if (_outstanding++ == 0)
            {
                _idle = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            }
        }

        item.State = TransferState.Queued;
        TransferChanged?.Invoke(this, item);

        try
        {
            await WriterFor(item).WriteAsync(item, cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            LeaveQueue();
            throw;
        }

        return item;
    }

    private ChannelWriter<TransferItem> WriterFor(TransferItem item) =>
        item.Direction == TransferDirection.Upload ? _uploadChannel.Writer : _downloadChannel.Writer;

    private void LeaveQueue()
    {
        TaskCompletionSource? finished = null;
        lock (_idleGate)
        {
            if (--_outstanding == 0)
            {
                finished = _idle;
            }
        }

        finished?.TrySetResult();
    }

    private async Task WorkAsync(ChannelReader<TransferItem> reader, CancellationToken cancellationToken)
    {
        try
        {
            await foreach (var item in reader.ReadAllAsync(cancellationToken).ConfigureAwait(false))
            {
                await ExecuteAsync(item, cancellationToken).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
        }
    }

    private async Task ExecuteAsync(TransferItem item, CancellationToken cancellationToken)
    {
        item.State = TransferState.Running;
        item.Error = null;
        TransferChanged?.Invoke(this, item);

        try
        {
            if (item.Direction == TransferDirection.Upload)
            {
                await _uploads.RunAsync(item, cancellationToken).ConfigureAwait(false);
            }
            else
            {
                await _downloads.RunAsync(item, cancellationToken).ConfigureAwait(false);
            }

            _store.Discard(item);
            Settle(item, TransferState.Done, null);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            item.State = TransferState.Queued;
            TransferChanged?.Invoke(this, item);
            LeaveQueue();
        }
        catch (Exception e)
        {
            HandleFailure(item, e, cancellationToken);
        }
    }

    private void HandleFailure(TransferItem item, Exception failure, CancellationToken cancellationToken)
    {
        if (failure is TransferFailedException { IsPermanent: true })
        {
            _store.Discard(item);
            Settle(item, TransferState.FailedPermanent, failure.Message);
            return;
        }

        item.Attempt++;
        if (item.Attempt >= _options.MaxAttempts)
        {
            Settle(item, TransferState.FailedRetryable, failure.Message);
            return;
        }

        item.Error = failure.Message;
        item.State = TransferState.Queued;
        TransferChanged?.Invoke(this, item);
        _ = RequeueAfterBackoffAsync(item, cancellationToken);
    }

    private async Task RequeueAfterBackoffAsync(TransferItem item, CancellationToken cancellationToken)
    {
        var delay = TimeSpan.FromTicks(Math.Min(
            _options.RetryMaxDelay.Ticks,
            _options.RetryBaseDelay.Ticks * (1L << Math.Min(item.Attempt - 1, 16))));

        try
        {
            await Task.Delay(delay, _options.TimeProvider, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            LeaveQueue();
            return;
        }

        try
        {
            await WriterFor(item).WriteAsync(item, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception e) when (e is OperationCanceledException or ChannelClosedException)
        {
            LeaveQueue();
        }
    }

    private void Settle(TransferItem item, TransferState state, string? error)
    {
        item.State = state;
        item.Error = error;
        TransferChanged?.Invoke(this, item);
        LeaveQueue();
    }
}
