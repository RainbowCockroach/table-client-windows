namespace Table.Core.Net;

/// <summary>Cancels a transfer that stops making progress; multi-GB transfers must not race an overall deadline (client DESIGN §2).</summary>
public sealed class InactivityWatchdog : IDisposable
{
    private readonly TimeSpan _timeout;
    private readonly CancellationTokenSource _cts = new();
    private readonly ITimer _timer;
    private readonly Lock _gate = new();
    private bool _disposed;

    public InactivityWatchdog(TimeSpan timeout, TimeProvider? timeProvider = null)
    {
        _timeout = timeout;
        var clock = timeProvider ?? TimeProvider.System;
        _timer = clock.CreateTimer(_ => Expire(), null, timeout, Timeout.InfiniteTimeSpan);
    }

    /// <summary>Cancelled once no progress has been reported for the timeout.</summary>
    public CancellationToken Token => _cts.Token;

    public bool TimedOut => _cts.IsCancellationRequested;

    public void RecordProgress()
    {
        lock (_gate)
        {
            if (_disposed || _cts.IsCancellationRequested)
            {
                return;
            }

            _timer.Change(_timeout, Timeout.InfiniteTimeSpan);
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
        }

        _timer.Dispose();
        _cts.Dispose();
    }

    private void Expire()
    {
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }
        }

        // Outside the lock: cancellation callbacks (an in-flight HTTP read aborting) run synchronously here.
        try
        {
            _cts.Cancel();
        }
        catch (ObjectDisposedException)
        {
        }
    }
}
