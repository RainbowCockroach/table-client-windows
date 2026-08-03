using System.Runtime.InteropServices;
using Windows.ApplicationModel.DataTransfer;
using Windows.ApplicationModel.DataTransfer.ShareTarget;
using Windows.Storage;

namespace Table.App.Services;

/// <summary>
/// The files an Explorer (or any app's) <em>Share</em> gesture handed us — the manifest's
/// <c>windows.shareTarget</c> extension, which replaced the SendTo shortcut (client DESIGN §4).
/// </summary>
internal static class ShareTarget
{
    /// <summary>
    /// The share UI stays up between <c>ReportStarted</c> and <c>ReportCompleted</c>, so it is dismissed as soon
    /// as the paths are in hand rather than when the uploads finish; the transfer reports itself by notification.
    /// </summary>
    public static async Task<IReadOnlyList<string>> FilesAsync(ShareOperation operation)
    {
        operation.ReportStarted();
        try
        {
            var files = await PathsAsync(operation.Data);
            operation.ReportCompleted();
            return files;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException or COMException)
        {
            operation.ReportError(e.Message);
            return [];
        }
    }

    private static async Task<IReadOnlyList<string>> PathsAsync(DataPackageView shared)
    {
        if (!shared.Contains(StandardDataFormats.StorageItems))
        {
            return [];
        }

        var items = await shared.GetStorageItemsAsync();

        // A share can carry items with no filesystem path at all (a stream-backed item from another app);
        // the upload queue takes source paths, so those are not ours to handle.
        return items.OfType<StorageFile>().Select(f => f.Path).Where(p => !string.IsNullOrEmpty(p)).ToArray();
    }
}
