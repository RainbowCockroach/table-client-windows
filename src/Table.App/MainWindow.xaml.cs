using Microsoft.UI.Xaml;
using Table.App.Views;

namespace Table.App;

public sealed partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();

        ExtendsContentIntoTitleBar = true;
        SetTitleBar(AppTitleBar);
        AppWindow.SetIcon("Assets/AppIcon.ico");
        AppWindow.Resize(new Windows.Graphics.SizeInt32(1100, 720));

        RootFrame.Navigate(typeof(MainPage));
        VisibilityChanged += async (_, e) => await App.Current.Main.SetWindowVisibleAsync(e.Visible);
        AppWindow.Closing += OnClosing;
    }

    private async void OnClosing(Microsoft.UI.Windowing.AppWindow sender, Microsoft.UI.Windowing.AppWindowClosingEventArgs args)
    {
        args.Cancel = true;
        if (App.Current.CloseToTray)
        {
            App.Current.HideWindow();
            return;
        }

        await App.Current.RequestExitAsync();
    }
}
