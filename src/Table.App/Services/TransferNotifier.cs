using System.Runtime.InteropServices;
using Microsoft.Windows.AppNotifications;
using Microsoft.Windows.AppNotifications.Builder;
using Table.App.ViewModels;
using Table.Core.Transfer;

namespace Table.App.Services;

/// <summary>Notifies on the transfers that finished; a completed download opens Explorer with the file selected (client DESIGN §4).</summary>
internal sealed class TransferNotifier : IDisposable
{
    private const string ActionArgument = "action";
    private const string PathArgument = "path";
    private const string RevealAction = "reveal";

    private readonly MainViewModel _main;
    private readonly TrayIcon _tray;

    /// <summary>
    /// <c>AppNotificationManager</c> needs the Windows App SDK Singleton package, which the MSIX pulls in as a
    /// framework dependency and an unpackaged run may lack (client DESIGN §6); without it the tray icon's own
    /// balloon says the same thing.
    /// </summary>
    private readonly bool _appNotifications;

    public TransferNotifier(MainViewModel main, TrayIcon tray)
    {
        _main = main;
        _tray = tray;
        _main.TransferStateChanged += OnTransferStateChanged;
        _appNotifications = TryRegister();
    }

    private static bool TryRegister()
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

    private static void OnNotificationInvoked(AppNotificationManager sender, AppNotificationActivatedEventArgs args)
    {
        if (args.Arguments.TryGetValue(ActionArgument, out var action) && action == RevealAction &&
            args.Arguments.TryGetValue(PathArgument, out var path))
        {
            Explorer.Reveal(path);
            return;
        }

        App.Current.ShowWindow();
    }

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
            _tray.Notify(message.Title, message.Body, message.RevealPath);
        }
    }

    private static AppNotification Build(Message message)
    {
        var builder = new AppNotificationBuilder().AddText(message.Title).AddText(message.Body);
        if (message.RevealPath is { } path)
        {
            builder.AddArgument(ActionArgument, RevealAction).AddArgument(PathArgument, path);
        }

        return builder.BuildNotification();
    }

    private static Message? Describe(TransferItem item) => item.State switch
    {
        TransferState.Done when item.Direction == TransferDirection.Upload =>
            new Message("On the table", $"{item.Name} is ready to pick up.", null),
        TransferState.Done =>
            new Message("Downloaded", $"{item.Name} — {item.PublishedPath}", item.PublishedPath),
        TransferState.FailedPermanent or TransferState.FailedRetryable =>
            new Message($"{Verb(item)} failed", $"{item.Name} — {item.Error}", null),
        _ => null,
    };

    private static string Verb(TransferItem item) => item.Direction == TransferDirection.Upload ? "Upload" : "Download";

    private sealed record Message(string Title, string Body, string? RevealPath);
}
