using System.Runtime.InteropServices;
using Microsoft.UI.Dispatching;
using Microsoft.Windows.AppLifecycle;
using Microsoft.Windows.AppNotifications;
using Microsoft.Windows.AppNotifications.Builder;
using Table.App.ViewModels;
using Table.Core.Transfer;
using Windows.ApplicationModel.Activation;

namespace Table.App.Services;

/// <summary>Notifies on the transfers that finished and routes the clicks back — reveal, open, retry (client DESIGN §4).</summary>
internal sealed class TransferNotifier : IDisposable
{
    private const string ActionArgument = "action";
    private const string PathArgument = "path";
    private const string TransferArgument = "transfer";
    private const string RevealAction = "reveal";
    private const string OpenAction = "open";
    private const string RetryAction = "retry";
    private const string NotificationGroup = "transfers";

    /// <summary>The notification platform's ceiling for an image loaded from disk; over it the whole notification fails to render, not just the image.</summary>
    private const long MaxThumbnailBytes = 3 * 1024 * 1024;

    private static readonly HashSet<string> ThumbnailExtensions =
        new(StringComparer.OrdinalIgnoreCase) { ".png", ".jpg", ".jpeg", ".gif", ".bmp" };

    private readonly MainViewModel _main;
    private readonly TrayIcon _tray;
    private readonly DispatcherQueue _dispatcher = DispatcherQueue.GetForCurrentThread();

    /// <summary>
    /// <c>Register</c> needs a COM activator — declared in the manifest when packaged, written to the registry by
    /// the SDK when not (client DESIGN §4) — and the Windows App SDK Singleton package that a self-contained
    /// build cannot carry (§6). Where it fails, the tray icon's own balloon says the same thing, minus the arguments.
    /// </summary>
    private readonly bool _appNotifications;

    /// <summary>The notification that launched this process, until whichever path reaches it first claims it.</summary>
    private IReadOnlyDictionary<string, string>? _launch;

    public TransferNotifier(MainViewModel main, TrayIcon tray)
    {
        _main = main;
        _tray = tray;
        _launch = ArgumentsOf(AppInstance.GetCurrent().GetActivatedEventArgs().Data);
        _main.TransferStateChanged += OnTransferStateChanged;
        _appNotifications = TryRegister();
    }

    /// <summary>
    /// Acts on the notification this process was launched by, if it was. Deferred until the queue has recovered,
    /// so a "Retry" clicked days later finds its transfer. A cold launch does not raise
    /// <c>NotificationInvoked</c> — the activation arrives through <c>GetActivatedEventArgs</c> instead — but
    /// whichever path reaches the arguments first consumes them, so neither can act twice.
    /// </summary>
    public void HandleLaunchActivation()
    {
        if (Claim() is { } launch)
        {
            Handle(launch);
        }
    }

    /// <summary>A notification click that started a second process and was redirected into this one.</summary>
    public bool TryHandleActivation(AppActivationArguments activation)
    {
        if (ArgumentsOf(activation.Data) is not { } arguments)
        {
            return false;
        }

        Handle(arguments);
        return true;
    }

    public void Dispose()
    {
        _main.TransferStateChanged -= OnTransferStateChanged;
        if (!_appNotifications)
        {
            return;
        }

        AppNotificationManager.Default.NotificationInvoked -= OnNotificationInvoked;
        AppNotificationManager.Default.Unregister();
    }

    /// <summary>
    /// The arguments of a notification activation, whichever shape it arrives in: the Windows App SDK's own
    /// when the platform calls into a registered process, and the WinRT
    /// <c>ToastNotificationActivatedEventArgs</c> — a raw <c>key=value;…</c> string — when a launched process
    /// hands its activation to the single instance (client DESIGN §6).
    /// </summary>
    private static IReadOnlyDictionary<string, string>? ArgumentsOf(object? activationData) => activationData switch
    {
        AppNotificationActivatedEventArgs notification => notification.Arguments.AsReadOnly(),
        ToastNotificationActivatedEventArgs toast => ParseArguments(toast.Argument),
        _ => null,
    };

    /// <summary>Undoes what the builder wrote: <c>key=value;…</c> with the values percent-encoded, which is what keeps a file name holding <c>;</c> or <c>=</c> from splitting a pair.</summary>
    private static IReadOnlyDictionary<string, string> ParseArguments(string? argument)
    {
        var parsed = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var pair in (argument ?? string.Empty).Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            var split = pair.Split('=', 2);
            if (split.Length == 2)
            {
                parsed[split[0]] = Uri.UnescapeDataString(split[1]);
            }
        }

        return parsed;
    }

    /// <summary>Handlers must be subscribed before <c>Register</c>, which otherwise throws <c>0x80070490</c> saying so.</summary>
    private bool TryRegister()
    {
        try
        {
            AppNotificationManager.Default.NotificationInvoked += OnNotificationInvoked;
            AppNotificationManager.Default.Register();
            return true;
        }
        catch (Exception e) when (e is COMException or TypeLoadException or DllNotFoundException)
        {
            AppNotificationManager.Default.NotificationInvoked -= OnNotificationInvoked;
            return false;
        }
    }

    private IReadOnlyDictionary<string, string>? Claim()
    {
        var launch = _launch;
        _launch = null;
        return launch;
    }

    private void OnNotificationInvoked(AppNotificationManager sender, AppNotificationActivatedEventArgs args)
    {
        Claim();
        Handle(args.Arguments.AsReadOnly());
    }

    private void Handle(IReadOnlyDictionary<string, string> arguments)
    {
        arguments.TryGetValue(PathArgument, out var path);
        arguments.TryGetValue(ActionArgument, out var action);

        switch (action)
        {
            case RevealAction when path is not null:
                Explorer.Reveal(path);
                break;
            case OpenAction when path is not null:
                Explorer.Open(path);
                break;
            case RetryAction when arguments.TryGetValue(TransferArgument, out var transferId):
                Retry(transferId);
                break;
            default:
                _dispatcher.TryEnqueue(() => App.Current.ShowWindow());
                break;
        }
    }

    /// <summary>The click arrives on a background thread; the queue and the window are the UI thread's.</summary>
    private void Retry(string transferId) => _dispatcher.TryEnqueue(async () =>
    {
        if (!await _main.RetryAsync(transferId))
        {
            App.Current.ShowWindow();
        }
    });

    private void OnTransferStateChanged(object? sender, TransferViewModel transfer)
    {
        if (Describe(transfer.Item) is not { } message)
        {
            return;
        }

        if (_appNotifications)
        {
            AppNotificationManager.Default.Show(Build(message));
        }
        else
        {
            _tray.Notify(message.Title, message.Detail is null ? message.Body : $"{message.Body}\n{message.Detail}", message.Path);
        }
    }

    /// <summary>Tagged per transfer, so the notification a retry produces replaces the failure it came from.</summary>
    private static AppNotification Build(Message message)
    {
        var builder = new AppNotificationBuilder()
            .SetGroup(NotificationGroup)
            .SetTag(message.Tag)
            .AddText(message.Title)
            .AddText(message.Body);

        if (message.Detail is { } detail)
        {
            builder.AddText(detail);
        }

        if (message.Path is { } path)
        {
            builder.AddArgument(ActionArgument, RevealAction).AddArgument(PathArgument, path);
            builder.AddButton(Button("Show in folder", RevealAction).AddArgument(PathArgument, path));
            builder.AddButton(Button("Open", OpenAction).AddArgument(PathArgument, path));
            AddThumbnail(builder, path);
        }

        if (message.RetryTransferId is { } transferId)
        {
            builder.AddButton(Button("Retry", RetryAction).AddArgument(TransferArgument, transferId));
        }

        return builder.BuildNotification();
    }

    /// <summary>Every button repeats the arguments it needs: a click reports the button's own set, not the notification's.</summary>
    private static AppNotificationButton Button(string content, string action) =>
        new AppNotificationButton(content).AddArgument(ActionArgument, action);

    private static void AddThumbnail(AppNotificationBuilder builder, string path)
    {
        if (!ThumbnailExtensions.Contains(Path.GetExtension(path)))
        {
            return;
        }

        try
        {
            if (new FileInfo(path).Length <= MaxThumbnailBytes)
            {
                builder.SetAppLogoOverride(new Uri(path), AppNotificationImageCrop.Default);
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or UriFormatException)
        {
        }
    }

    private static Message? Describe(TransferItem item) => item.State switch
    {
        TransferState.Done when item.Direction == TransferDirection.Upload =>
            new Message("On the table", $"{item.Name} is ready to pick up.", Display.Bytes(item.Size), null, null, item.Id),
        TransferState.Done =>
            new Message("Downloaded", item.Name, SavedTo(item.PublishedPath), item.PublishedPath, null, item.Id),
        TransferState.FailedRetryable =>
            new Message($"{Verb(item)} failed", item.Name, item.Error, null, item.Id, item.Id),
        TransferState.FailedPermanent =>
            new Message($"{Verb(item)} failed", item.Name, item.Error, null, null, item.Id),
        _ => null,
    };

    private static string? SavedTo(string? publishedPath) =>
        publishedPath is null ? null : $"Saved to {Path.GetDirectoryName(publishedPath)}";

    private static string Verb(TransferItem item) => item.Direction == TransferDirection.Upload ? "Upload" : "Download";

    private sealed record Message(
        string Title,
        string Body,
        string? Detail,
        string? Path,
        string? RetryTransferId,
        string Tag);
}
