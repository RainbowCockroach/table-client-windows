using Microsoft.UI.Xaml;
using Table.App.Services;
using Table.App.ViewModels;

namespace Table.App;

public partial class App : Application
{
    private MainWindow? _window;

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
        _window.Activate();
        _ = Main.ReloadAsync();
    }
}
