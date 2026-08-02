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
    private readonly MenuFlyout _menu = new();

    private string? _revealPath;

    public TrayIcon(MainViewModel main)
    {
        _main = main;
        _main.TransferStateChanged += OnTransferStateChanged;

        _icon = new TaskbarIcon
        {
            ToolTipText = "table",
            Icon = new System.Drawing.Icon(Path.Combine(AppContext.BaseDirectory, "Assets", "AppIcon.ico")),
            ContextMenuMode = ContextMenuMode.PopupMenu,
            NoLeftClickDelay = true,
            LeftClickCommand = new TrayCommand(() => App.Current.ShowWindow()),
        };
        FillMenu();
        _icon.ContextFlyout = _menu;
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

    /// <summary>The notification path for an unpackaged run, where <c>AppNotificationManager</c> has no Singleton package; see <see cref="TransferNotifier"/>.</summary>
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

    private void OnTransferStateChanged(object? sender, TransferViewModel transfer) => FillMenu();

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
    /// Refills the one flyout in place. Assigning a new <c>ContextFlyout</c> instead would be a process
    /// hazard: H.NotifyIcon 2.4.1 keeps its window-subclass callback in a single static field that each
    /// context-menu window overwrites, so the orphaned delegate is collected and the next message to the
    /// older window fails the process (<c>0x80131623</c>). Safe here because <c>ContextMenuMode.PopupMenu</c>
    /// builds the native menu from these items when the menu is shown, not when they change.
    /// </summary>
    private void FillMenu()
    {
        _menu.Items.Clear();
        _menu.Items.Add(Item("Open table", () => App.Current.ShowWindow()));
        _menu.Items.Add(Item("Put clipboard files on the table", async () => await App.Current.UploadFromClipboardAsync()));

        var recent = _main.Transfers.Take(RecentCount).ToArray();
        if (recent.Length > 0)
        {
            _menu.Items.Add(new MenuFlyoutSeparator());
            foreach (var transfer in recent)
            {
                _menu.Items.Add(RecentItem(transfer));
            }
        }

        _menu.Items.Add(new MenuFlyoutSeparator());
        _menu.Items.Add(Item("Exit", async () => await App.Current.RequestExitAsync()));
    }

    private static MenuFlyoutItem RecentItem(TransferViewModel transfer)
    {
        var path = transfer.Item.PublishedPath;
        var item = Item($"{transfer.Name} — {transfer.Detail}", () => Explorer.Reveal(path!));
        item.IsEnabled = path is not null;
        return item;
    }

    /// <summary>A native menu item, so the action has to be a command — the popup menu never raises <c>Click</c>.</summary>
    private static MenuFlyoutItem Item(string text, Action invoke) =>
        new() { Text = Escaped(text), Command = new TrayCommand(invoke) };

    /// <summary><c>AppendMenu</c> reads a lone ampersand as an access key, and file names carry them.</summary>
    private static string Escaped(string text) => text.Replace("&", "&&");

    /// <summary>Both the icon's left click and every menu item are commands rather than events; this is the whole binding surface the app needs.</summary>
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
