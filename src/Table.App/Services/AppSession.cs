using Table.Core.Api;
using Table.Core.Settings;
using Table.Core.Transfer;

namespace Table.App.Services;

/// <summary>The app's one connection to a server: stored settings, the key from Credential Manager, and the queue built from them.</summary>
public sealed class AppSession : IAsyncDisposable
{
    private readonly SettingsStore _settings = new();
    private readonly CredentialStore _credentials = new();

    public AppSession()
    {
        Settings = _settings.Load();
        ApiKey = ReadApiKey();
        Connect();
    }

    /// <summary>Raised after the client and queue have been rebuilt from new settings.</summary>
    public event EventHandler? ConnectionChanged;

    public event EventHandler<TransferItem>? TransferChanged;

    public TableSettings Settings { get; private set; }

    public string? ApiKey { get; private set; }

    public TableClient? Client { get; private set; }

    public TransferQueue? Queue { get; private set; }

    /// <summary>Why there is no client, in words the settings page can show; null once connected.</summary>
    public string? ConfigurationError { get; private set; }

    public bool IsConfigured => Client is not null;

    public async Task ApplyAsync(TableSettings settings, string? apiKey)
    {
        _settings.Save(settings);
        WriteApiKey(apiKey);
        Settings = settings;
        ApiKey = apiKey;

        await DisconnectAsync().ConfigureAwait(true);
        Connect();
        ConnectionChanged?.Invoke(this, EventArgs.Empty);
    }

    public async ValueTask DisposeAsync() => await DisconnectAsync().ConfigureAwait(false);

    private string? ReadApiKey()
    {
        try
        {
            return _credentials.Read();
        }
        catch (Exception e) when (e is PlatformNotSupportedException or System.ComponentModel.Win32Exception)
        {
            return null;
        }
    }

    private void WriteApiKey(string? apiKey)
    {
        if (string.IsNullOrWhiteSpace(apiKey))
        {
            _credentials.Delete();
            return;
        }

        _credentials.Write(apiKey);
    }

    private void Connect()
    {
        ConfigurationError = Describe();
        if (ConfigurationError is not null)
        {
            return;
        }

        try
        {
            Client = new TableClient(new TableClientOptions
            {
                HostUrl = Settings.HostUrl,
                ApiKey = ApiKey!,
                AllowInsecureHttp = Settings.AllowInsecureHttp,
            });
        }
        catch (ArgumentException e)
        {
            ConfigurationError = e.Message;
            return;
        }

        Queue = new TransferQueue(Client, new TransferOptions
        {
            StateDirectory = _settings.StateDirectory,
            DownloadsDirectory = Settings.DownloadsDirectory,
        });
        Queue.TransferChanged += OnTransferChanged;
        Queue.Start();
    }

    private string? Describe()
    {
        if (!Settings.IsConfigured)
        {
            return "No server configured yet — add the host URL and API key in Settings.";
        }

        return string.IsNullOrEmpty(ApiKey) ? "No API key stored — add it in Settings." : null;
    }

    /// <summary>Cancels the workers; whatever was mid-flight stays in its sidecar and resumes on the next recovery (conformance rule 14).</summary>
    private async Task DisconnectAsync()
    {
        if (Queue is { } queue)
        {
            queue.TransferChanged -= OnTransferChanged;
            await queue.DisposeAsync().ConfigureAwait(true);
            Queue = null;
        }

        Client?.Dispose();
        Client = null;
    }

    private void OnTransferChanged(object? sender, TransferItem item) => TransferChanged?.Invoke(this, item);
}
