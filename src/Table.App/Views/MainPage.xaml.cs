using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Table.App.ViewModels;
using Windows.ApplicationModel.DataTransfer;
using Windows.Storage;
using Windows.Storage.Pickers;

namespace Table.App.Views;

public sealed partial class MainPage : Page
{
    public MainPage() => InitializeComponent();

    public MainViewModel Vm => App.Current.Main;

    private async void AddFiles_Click(object sender, RoutedEventArgs e)
    {
        var picker = new FileOpenPicker();
        WinRT.Interop.InitializeWithWindow.Initialize(picker, App.Current.WindowHandle);
        picker.FileTypeFilter.Add("*");

        var files = await picker.PickMultipleFilesAsync();
        if (files.Count > 0)
        {
            await Vm.UploadAsync(files.Select(f => f.Path));
        }
    }

    private async void DownloadAll_Click(object sender, RoutedEventArgs e) => await Vm.DownloadAllAsync();

    private async void Refresh_Click(object sender, RoutedEventArgs e) => await Vm.RefreshAsync();

    private void Settings_Click(object sender, RoutedEventArgs e) => Frame.Navigate(typeof(SettingsPage));

    private async void DownloadFile_Click(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).DataContext is RemoteFileViewModel file)
        {
            await Vm.DownloadAsync(file);
        }
    }

    private async void DeleteFile_Click(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).DataContext is not RemoteFileViewModel file)
        {
            return;
        }

        var confirm = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = $"Remove {file.Name}?",
            Content = "It disappears from every device that has not downloaded it yet.",
            PrimaryButtonText = "Remove",
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Close,
        };

        if (await confirm.ShowAsync() == ContentDialogResult.Primary)
        {
            await Vm.DeleteAsync(file);
        }
    }

    private async void RetryTransfer_Click(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).DataContext is TransferViewModel transfer)
        {
            await Vm.RetryAsync(transfer);
        }
    }

    private void ClearFinished_Click(object sender, RoutedEventArgs e) => Vm.ClearFinishedTransfers();

    private void Page_DragEnter(object sender, DragEventArgs e)
    {
        if (e.DataView.Contains(StandardDataFormats.StorageItems))
        {
            DropHint.Visibility = Visibility.Visible;
        }
    }

    private void Page_DragLeave(object sender, DragEventArgs e) => DropHint.Visibility = Visibility.Collapsed;

    private void Page_DragOver(object sender, DragEventArgs e)
    {
        e.AcceptedOperation = e.DataView.Contains(StandardDataFormats.StorageItems)
            ? DataPackageOperation.Copy
            : DataPackageOperation.None;
        e.DragUIOverride.Caption = "Put on the table";
    }

    private async void Page_Drop(object sender, DragEventArgs e)
    {
        DropHint.Visibility = Visibility.Collapsed;
        if (!e.DataView.Contains(StandardDataFormats.StorageItems))
        {
            return;
        }

        // The drop event must return before the data view is read, or the source releases it first.
        var deferral = e.GetDeferral();
        try
        {
            var items = await e.DataView.GetStorageItemsAsync();
            var files = items.OfType<StorageFile>().Select(f => f.Path).ToArray();
            await Vm.UploadAsync(files);
            if (files.Length < items.Count)
            {
                Vm.Note("Folders were skipped; the table takes single files.");
            }
        }
        finally
        {
            deferral.Complete();
        }
    }
}
