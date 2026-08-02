using Table.Core.Api;
using Table.Core.Settings;
using Table.Core.Transfer;

namespace Table.Cli;

internal sealed class Session : IAsyncDisposable
{
    private TransferQueue? _queue;

    private Session(TableClient client, TableSettings settings)
    {
        Client = client;
        Settings = settings;
    }

    public TableClient Client { get; }

    public TableSettings Settings { get; }

    public static Session Open()
    {
        var settings = Config.Effective();
        if (!settings.IsConfigured)
        {
            throw new UsageException($"No server configured. Run 'table config set --host <url>' or set {Config.UrlVariable}.");
        }

        var apiKey = Config.ApiKey()
            ?? throw new UsageException($"No API key stored. Run 'table config key' or set {Config.KeyVariable}.");

        try
        {
            return new Session(
                new TableClient(new TableClientOptions
                {
                    HostUrl = settings.HostUrl,
                    ApiKey = apiKey,
                    AllowInsecureHttp = settings.AllowInsecureHttp,
                }),
                settings);
        }
        catch (ArgumentException e)
        {
            throw new UsageException(
                $"{Format.Message(e)} (host: {settings.HostUrl}; 'table config set --allow-http' permits plain http.)");
        }
    }

    public TransferQueue Queue()
    {
        if (_queue is not null)
        {
            return _queue;
        }

        _queue = new TransferQueue(Client, new TransferOptions
        {
            StateDirectory = Config.Store.StateDirectory,
            DownloadsDirectory = Settings.DownloadsDirectory,
        });
        _queue.Start();
        return _queue;
    }

    /// <summary>Conformance rule 14: anything a previous run left in the sidecars resumes before new work is queued.</summary>
    public async Task RecoverAsync(CancellationToken cancellationToken)
    {
        var recovered = await Queue().RecoverAsync(cancellationToken).ConfigureAwait(false);
        if (recovered.Count > 0)
        {
            Output.Line($"resuming {recovered.Count} interrupted transfer(s)");
        }
    }

    /// <summary>Waits out the queue; a Ctrl-C here leaves the partial bytes and their sidecars for <c>table resume</c>.</summary>
    public async Task<int> DrainAsync(TransferReporter reporter, CancellationToken cancellationToken)
    {
        await Queue().WhenIdle().WaitAsync(cancellationToken).ConfigureAwait(false);
        Output.Status(string.Empty);
        return reporter.Failures == 0 ? ExitCode.Success : ExitCode.Failure;
    }

    public async ValueTask DisposeAsync()
    {
        if (_queue is not null)
        {
            await _queue.DisposeAsync().ConfigureAwait(false);
        }

        Client.Dispose();
    }
}
