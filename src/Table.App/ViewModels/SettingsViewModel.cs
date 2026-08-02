using System.Runtime.InteropServices;
using Table.App.Services;
using Table.Core.Api;
using Table.Core.Settings;
using Table.Core.Transfer;

namespace Table.App.ViewModels;

public sealed class SettingsViewModel : ObservableObject
{
    private readonly AppSession _session;

    private string _hostUrl;
    private string _apiKey;
    private bool _allowInsecureHttp;
    private string? _downloadsDirectory;
    private bool _closeToTray;
    private bool _sendToEntry;
    private string? _message;
    private bool _isBusy;

    public SettingsViewModel(AppSession session)
    {
        _session = session;
        _hostUrl = session.Settings.HostUrl;
        _apiKey = session.ApiKey ?? string.Empty;
        _allowInsecureHttp = session.Settings.AllowInsecureHttp;
        _downloadsDirectory = session.Settings.DownloadsDirectory;
        _closeToTray = session.Settings.CloseToTray;
        _sendToEntry = SendToShortcut.Exists;
    }

    public string HostUrl
    {
        get => _hostUrl;
        set => Set(ref _hostUrl, value);
    }

    public string ApiKey
    {
        get => _apiKey;
        set => Set(ref _apiKey, value);
    }

    public bool AllowInsecureHttp
    {
        get => _allowInsecureHttp;
        set => Set(ref _allowInsecureHttp, value);
    }

    public string? DownloadsDirectory
    {
        get => _downloadsDirectory;
        set
        {
            if (Set(ref _downloadsDirectory, value))
            {
                Raise(nameof(DownloadsDescription));
            }
        }
    }

    public string DownloadsDescription => DownloadsDirectory ?? $"{LocalPaths.Downloads()} (system default)";

    public bool CloseToTray
    {
        get => _closeToTray;
        set => Set(ref _closeToTray, value);
    }

    /// <summary>Lives in the SendTo folder rather than in the settings file, so it is read back from there.</summary>
    public bool SendToEntry
    {
        get => _sendToEntry;
        set => Set(ref _sendToEntry, value);
    }

    public string? Message
    {
        get => _message;
        private set
        {
            if (Set(ref _message, value))
            {
                Raise(nameof(HasMessage));
            }
        }
    }

    public bool HasMessage => Message is not null;

    public bool IsBusy
    {
        get => _isBusy;
        private set => Set(ref _isBusy, value);
    }

    /// <summary>Talks to the server with the values on screen, not the stored ones, so a bad key is caught before it is saved.</summary>
    public async Task TestAsync()
    {
        IsBusy = true;
        try
        {
            using var client = new TableClient(new TableClientOptions
            {
                HostUrl = HostUrl,
                ApiKey = ApiKey,
                AllowInsecureHttp = AllowInsecureHttp,
            });

            var files = await client.ListFilesAsync();
            Message = $"Connected to {client.BaseAddress.Host} — {files.Count} file(s) on the table.";
        }
        catch (Exception e) when (e is ArgumentException or TableApiException or HttpRequestException or TimeoutException or IOException)
        {
            Message = Describe(e);
        }
        finally
        {
            IsBusy = false;
        }
    }

    public async Task<bool> SaveAsync()
    {
        IsBusy = true;
        try
        {
            await _session.ApplyAsync(
                new TableSettings
                {
                    HostUrl = HostUrl.Trim(),
                    AllowInsecureHttp = AllowInsecureHttp,
                    DownloadsDirectory = DownloadsDirectory,
                    CloseToTray = CloseToTray,
                },
                ApiKey);

            Message = ApplySendToEntry() ?? _session.ConfigurationError;
            return _session.ConfigurationError is null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        {
            Message = $"Could not save the settings: {e.Message}";
            return false;
        }
        finally
        {
            IsBusy = false;
        }
    }

    /// <summary>Returns what went wrong, or null; a shortcut that cannot be written is not a reason to reject the rest.</summary>
    private string? ApplySendToEntry()
    {
        if (SendToEntry == SendToShortcut.Exists)
        {
            return null;
        }

        try
        {
            if (SendToEntry)
            {
                SendToShortcut.Create();
            }
            else
            {
                SendToShortcut.Remove();
            }

            return null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or COMException)
        {
            SendToEntry = SendToShortcut.Exists;
            return $"Saved, but the Explorer \"Send to\" entry could not be changed: {e.Message}";
        }
    }

    /// <summary>Drops the parameter name <see cref="ArgumentException"/> appends, which means nothing on screen.</summary>
    private static string Describe(Exception error)
    {
        var suffix = error.Message.IndexOf(" (Parameter", StringComparison.Ordinal);
        return suffix < 0 ? error.Message : error.Message[..suffix];
    }
}
