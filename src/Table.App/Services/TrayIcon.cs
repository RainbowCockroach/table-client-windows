using System.Windows.Input;
using H.NotifyIcon;
using H.NotifyIcon.Core;
using Microsoft.UI.Xaml.Controls;
using Table.App.ViewModels;

namespace Table.App.Services;

/// <summary>The notification-area icon: a click opens the window, the menu holds recent transfers and a paste action (client DESIGN §4).</summary>
internal sealed class TrayIcon : IDisposable
{
    private const int RecentCount = 5;

    private readonly MainViewModel _main;
    private readonly TaskbarIcon _icon;

    private string? _revealPath;
    private bool _menuOpen;

    public TrayIcon(MainViewModel main)
    {
        _main = main;
        _main.TransferStateChanged += OnTransferStateChanged;

        _icon = new TaskbarIcon
        {
            ToolTipText = "table",
            Icon = new System.Drawing.Icon(Path.Combine(AppContext.BaseDirectory, "Assets", "AppIcon.ico")),
            ContextMenuMode = ContextMenuMode.SecondWindow,
            NoLeftClickDelay = true,
            LeftClickCommand = new TrayCommand(() => App.Current.ShowWindow()),
        };
        RebuildMenu();
        _icon.ForceCreate();

        // The WinUI TaskbarIcon surfaces no balloon-click event; the message window underneath it does.
        _icon.TrayIcon.MessageWindow.MouseEventReceived += (_, e) =>
        {
            if (e.MouseEvent == MouseEvent.BalloonToolTipClicked)
            {
                OnBalloonClicked();
            }
        };
    }

    /// <summary>The notification path on machines without the Singleton package; see <see cref="TransferNotifier"/>.</summary>
    public void Notify(string title, string body, string? revealPath)
    {
        _revealPath = revealPath;
        _icon.ShowNotification(title, body, NotificationIcon.Info);
    }

    public void Dispose()
    {
        _main.TransferStateChanged -= OnTransferStateChanged;
        _icon.Dispose();
    }

    private void OnTransferStateChanged(object? sender, TransferViewModel transfer) => RebuildMenu();

    /// <summary>A balloon carries no arguments, so the click reveals whatever the last one was about.</summary>
    private void OnBalloonClicked()
    {
        if (_revealPath is { } path)
        {
            Explorer.Reveal(path);
            return;
        }

        App.Current.ShowWindow();
    }

    /// <summary>
    /// A whole new flyout: items added to the one already attached to the icon never reach the menu.
    /// Never while the menu is showing — replacing the flyout under an open menu can fail the process.
    /// </summary>
    private void RebuildMenu()
    {
        if (_menuOpen)
        {
            return;
        }

        var menu = new MenuFlyout();
        menu.Items.Add(Item("Open table", () => App.Current.ShowWindow()));
        menu.Items.Add(Item("Put clipboard files on the table", async () => await App.Current.UploadFromClipboardAsync()));

        var recent = _main.Transfers.Take(RecentCount).ToArray();
        if (recent.Length > 0)
        {
            menu.Items.Add(new MenuFlyoutSeparator());
            foreach (var transfer in recent)
            {
                menu.Items.Add(RecentItem(transfer));
            }
        }

        menu.Items.Add(new MenuFlyoutSeparator());
        menu.Items.Add(Item("Exit", async () => await App.Current.RequestExitAsync()));

        menu.Opening += (_, _) => _menuOpen = true;
        menu.Closed += (_, _) =>
        {
            _menuOpen = false;
            RebuildMenu();
        };

        _icon.ContextFlyout = menu;
    }

    private static MenuFlyoutItem RecentItem(TransferViewModel transfer)
    {
        var item = Item(
            $"{transfer.Name} — {transfer.Detail}",
            () => Explorer.Reveal(transfer.Item.PublishedPath!));
        item.IsEnabled = transfer.Item.PublishedPath is not null;
        return item;
    }

    private static MenuFlyoutItem Item(string text, Action invoke)
    {
        var item = new MenuFlyoutItem { Text = text };
        item.Click += (_, _) => invoke();
        return item;
    }

    /// <summary>The tray icon's left click is a command, not an event; this is the whole binding surface the app needs.</summary>
    private sealed class TrayCommand(Action invoke) : ICommand
    {
        public event EventHandler? CanExecuteChanged
        {
            add { }
            remove { }
        }

        public bool CanExecute(object? parameter) => true;

        public void Execute(object? parameter) => invoke();
    }
}
