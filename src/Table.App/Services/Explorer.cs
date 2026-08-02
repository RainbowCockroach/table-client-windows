using System.Diagnostics;

namespace Table.App.Services;

internal static class Explorer
{
    /// <summary>Opens the containing folder with the file selected; a missing file falls back to the folder.</summary>
    public static void Reveal(string path)
    {
        var arguments = File.Exists(path)
            ? $"/select,\"{path}\""
            : $"\"{Path.GetDirectoryName(path)}\"";

        try
        {
            using var explorer = Process.Start(new ProcessStartInfo("explorer.exe", arguments) { UseShellExecute = true });
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
        }
    }
}
