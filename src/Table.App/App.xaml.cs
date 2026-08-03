using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.Windows.AppLifecycle;
using Table.App.Services;
using Table.App.ViewModels;
using Windows.ApplicationModel.DataTransfer;
using Windows.Storage;

namespace Table.App;

public partial class App : Application
{
    private readonly DispatcherQueue _dispatcher = DispatcherQueue.GetForCurrentThread();

    private MainWindow? _window;
    private TrayIcon? _tray;
    private TransferNotifier? _notifier;
    private bool _exiting;

    public App()
    {
        InitializeComponent();
        Session = new AppSession();
        Main = new MainViewModel(Session);
    }

    public static new App Current => (App)Application.Current;

    public AppSession Session { get; }

    public MainViewModel Main { get; }

    /// <summary>The window handle the file and folder pickers parent themselves to.</summary>
    public IntPtr WindowHandle => _window is null ? IntPtr.Zero : WinRT.Interop.WindowNative.GetWindowHandle(_window);

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        _window = new MainWindow();
        _tray = new TrayIcon(Main);
        _notifier = new TransferNotifier(Main, _tray);
        AppInstance.GetCurrent().Activated += OnRedirected;

        _window.Activate();
        _ = StartAsync();
    }

    public void ShowWindow()
    {
        if (_window is null)
        {
            return;
        }

        _window.AppWindow.Show();
        _window.Activate();
    }

    /// <summary>The close button when "keep in the tray" is on; the window survives so its state does too.</summary>
    public void HideWindow() => _window?.AppWindow.Hide();

    public bool CloseToTray => Session.Settings.CloseToTray;

    /// <summary>Client DESIGN §7: a real exit with transfers still running asks first, once.</summary>
    public async Task RequestExitAsync()
    {
        if (_exiting)
        {
            return;
        }

        var active = Main.ActiveTransferCount;
        if (active > 0 && !await ConfirmExitAsync(active))
        {
            return;
        }

        _exiting = true;
        _notifier?.Dispose();
        _tray?.Dispose();
        await Session.DisposeAsync();
        Exit();
    }

    public async Task UploadFromClipboardAsync()
    {
        var clipboard = Clipboard.GetContent();
        if (!clipboard.Contains(StandardDataFormats.StorageItems))
        {
            Main.Note("Nothing to put on the table — the clipboard holds no files.");
            ShowWindow();
            return;
        }

        var items = await clipboard.GetStorageItemsAsync();
        await Main.UploadAsync(items.OfType<StorageFile>().Select(f => f.Path));
    }

    private async Task StartAsync()
    {
        await Main.ReloadAsync();
        await Main.UploadAsync(await ActivationFiles.FromAsync(AppInstance.GetCurrent().GetActivatedEventArgs()));

        // After recovery, so a "Retry" clicked on an old notification finds the transfer it names.
        _notifier?.HandleLaunchActivation();
    }

    /// <summary>A second launch — a share, or the user starting the app again — arrives here instead of starting a process.</summary>
    private void OnRedirected(object? sender, AppActivationArguments activation)
    {
        if (_notifier?.TryHandleActivation(activation) == true)
        {
            return;
        }

        _dispatcher.TryEnqueue(async () =>
        {
            var files = await ActivationFiles.FromAsync(activation);
            if (files.Count == 0)
            {
                ShowWindow();
                return;
            }

            // A share is not a request to be looked at; the notification reports how it went.
            await Main.UploadAsync(files);
        });
    }

    private async Task<bool> ConfirmExitAsync(int active)
    {
        if (_window?.Content.XamlRoot is not { } root)
        {
            return true;
        }

        ShowWindow();
        var confirm = new ContentDialog
        {
            XamlRoot = root,
            Title = active == 1 ? "One transfer is still running" : $"{active} transfers are still running",
            Content = "Quitting stops them. They resume from where they stopped the next time table starts.",
            PrimaryButtonText = "Quit anyway",
            CloseButtonText = "Keep running",
            DefaultButton = ContentDialogButton.Close,
        };

        return await confirm.ShowAsync() == ContentDialogResult.Primary;
    }
}
