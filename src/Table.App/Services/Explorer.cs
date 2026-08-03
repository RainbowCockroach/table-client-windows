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

        Start(new ProcessStartInfo("explorer.exe", arguments));
    }

    /// <summary>Hands the file to whatever normally opens it; a missing file reveals its folder instead.</summary>
    public static void Open(string path)
    {
        if (!File.Exists(path))
        {
            Reveal(path);
            return;
        }

        Start(new ProcessStartInfo(path));
    }

    private static void Start(ProcessStartInfo start)
    {
        start.UseShellExecute = true;
        try
        {
            using var started = Process.Start(start);
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
        }
    }
}
