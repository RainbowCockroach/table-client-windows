using Table.Core.Transfer;

namespace Table.Cli;

/// <summary>Renders queue events: a live status line for what is running, one permanent line per finished transfer.</summary>
internal sealed class TransferReporter : IDisposable
{
    private static readonly TimeSpan RedrawInterval = TimeSpan.FromMilliseconds(100);

    private readonly TransferQueue _queue;
    private readonly Lock _gate = new();
    private readonly Dictionary<string, TransferItem> _active = [];
    private readonly HashSet<string> _reported = [];
    private long _nextRedraw;

    public TransferReporter(TransferQueue queue)
    {
        _queue = queue;
        queue.TransferChanged += OnChanged;
    }

    public int Failures { get; private set; }

    public void Dispose() => _queue.TransferChanged -= OnChanged;

    private void OnChanged(object? sender, TransferItem item)
    {
        lock (_gate)
        {
            if (item.IsTerminal)
            {
                _active.Remove(item.Id);
                if (_reported.Add(item.Id))
                {
                    Finish(item);
                }

                Redraw(force: true);
                return;
            }

            _active[item.Id] = item;
            Redraw(force: false);
        }
    }

    private void Finish(TransferItem item)
    {
        switch (item.State)
        {
            case TransferState.Done when item.Direction == TransferDirection.Upload:
                Output.Line($"pushed  {item.Name}  ({Format.Bytes(item.Size)})");
                break;
            case TransferState.Done:
                Output.Line($"pulled  {item.Name}  -> {item.PublishedPath}");
                break;
            default:
                Failures++;
                Output.Line($"failed  {item.Name}: {item.Error}");
                break;
        }
    }

    private void Redraw(bool force)
    {
        var now = Environment.TickCount64;
        if (!force && now < _nextRedraw)
        {
            return;
        }

        _nextRedraw = now + (long)RedrawInterval.TotalMilliseconds;

        if (_active.Count == 0)
        {
            Output.Status(string.Empty);
            return;
        }

        Output.Status(_active.Count == 1 ? Detail(_active.Values.First()) : Summary());
    }

    private static string Detail(TransferItem item)
    {
        var verb = item.Direction == TransferDirection.Upload ? "push" : "pull";
        var progress = item.State == TransferState.Verifying
            ? "verifying"
            : $"{Format.Bytes(item.BytesTransferred)}/{Format.Bytes(item.Size)}  {Format.Percent(item.BytesTransferred, item.Size)}";
        var attempt = item.Attempt > 0 ? $"  (attempt {item.Attempt + 1})" : string.Empty;
        return $"{verb}  {item.Name}  {progress}{attempt}";
    }

    private string Summary()
    {
        long done = 0, total = 0;
        foreach (var item in _active.Values)
        {
            done += item.BytesTransferred;
            total += item.Size;
        }

        return $"{_active.Count} transfers  {Format.Bytes(done)}/{Format.Bytes(total)}  {Format.Percent(done, total)}";
    }
}
