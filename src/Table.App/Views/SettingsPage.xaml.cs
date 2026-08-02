using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Table.App.ViewModels;
using Windows.Storage.Pickers;

namespace Table.App.Views;

public sealed partial class SettingsPage : Page
{
    public SettingsPage()
    {
        InitializeComponent();
        Vm = new SettingsViewModel(App.Current.Session);
    }

    public SettingsViewModel Vm { get; }

    private async void Save_Click(object sender, RoutedEventArgs e)
    {
        if (await Vm.SaveAsync() && Frame.CanGoBack)
        {
            Frame.GoBack();
        }
    }

    private async void Test_Click(object sender, RoutedEventArgs e) => await Vm.TestAsync();

    private async void ChooseFolder_Click(object sender, RoutedEventArgs e)
    {
        var picker = new FolderPicker();
        WinRT.Interop.InitializeWithWindow.Initialize(picker, App.Current.WindowHandle);
        picker.FileTypeFilter.Add("*");

        var folder = await picker.PickSingleFolderAsync();
        if (folder is not null)
        {
            Vm.DownloadsDirectory = folder.Path;
        }
    }

    private void ResetFolder_Click(object sender, RoutedEventArgs e) => Vm.DownloadsDirectory = null;

    private void Back_Click(object sender, RoutedEventArgs e)
    {
        if (Frame.CanGoBack)
        {
            Frame.GoBack();
        }
    }
}
