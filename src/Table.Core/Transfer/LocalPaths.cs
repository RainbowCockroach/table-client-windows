using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace Table.Core.Transfer;

/// <summary>Filesystem locations the client owns, plus the collision rule for publishing a download.</summary>
public static class LocalPaths
{
    private static readonly Guid DownloadsFolderId = new("374DE290-123F-4565-9164-39C4925E467B");

    /// <summary><c>%USERPROFILE%\.table</c> — settings file and the <c>tmp</c> directory live here.</summary>
    public static string DefaultStateDirectory => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
        ".table");

    /// <summary>Where the state directory lived before DESIGN §3 moved it off <c>AppData</c>.</summary>
    public static string LegacyStateDirectory => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "table");

    /// <summary>
    /// Called once at startup by each client: settings and resumable sidecars written before the
    /// move would otherwise be stranded in a directory nothing reads any more.
    /// </summary>
    public static void MigrateLegacyStateDirectory(string? legacy = null, string? current = null)
    {
        legacy ??= LegacyStateDirectory;
        current ??= DefaultStateDirectory;

        if (!Directory.Exists(legacy) || Directory.Exists(current))
        {
            return;
        }

        try
        {
            Directory.Move(legacy, current);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Losing the race against the other client is the same outcome as winning it.
        }
    }

    /// <summary>The real Downloads folder, which OneDrive and folder redirection can move off the profile path.</summary>
    public static string Downloads()
    {
        if (OperatingSystem.IsWindows() && TryGetKnownFolder(DownloadsFolderId, out var path))
        {
            return path;
        }

        return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
    }

    /// <summary>Returns <paramref name="fileName"/> in <paramref name="directory"/>, renamed <c>name (2).ext</c> until it is free.</summary>
    public static string UniquePathIn(string directory, string fileName)
    {
        var safeName = SanitizeFileName(fileName);
        var candidate = Path.Combine(directory, safeName);
        if (!Exists(candidate))
        {
            return candidate;
        }

        var stem = Path.GetFileNameWithoutExtension(safeName);
        var extension = Path.GetExtension(safeName);
        for (var n = 2; ; n++)
        {
            candidate = Path.Combine(directory, $"{stem} ({n}){extension}");
            if (!Exists(candidate))
            {
                return candidate;
            }
        }
    }

    /// <summary>The server treats names as opaque, so a name that arrives with path separators must not escape the target directory.</summary>
    public static string SanitizeFileName(string fileName)
    {
        var name = Path.GetFileName(fileName.Replace('/', Path.DirectorySeparatorChar));
        foreach (var invalid in Path.GetInvalidFileNameChars())
        {
            name = name.Replace(invalid, '_');
        }

        name = name.Trim().TrimEnd('.');
        return name.Length == 0 ? "download" : name;
    }

    private static bool Exists(string path) => File.Exists(path) || Directory.Exists(path);

    [SupportedOSPlatform("windows")]
    private static bool TryGetKnownFolder(Guid folderId, out string path)
    {
        var result = SHGetKnownFolderPath(in folderId, 0, IntPtr.Zero, out var buffer);
        try
        {
            if (result == 0 && buffer != IntPtr.Zero)
            {
                path = Marshal.PtrToStringUni(buffer) ?? string.Empty;
                return path.Length > 0;
            }

            path = string.Empty;
            return false;
        }
        finally
        {
            if (buffer != IntPtr.Zero)
            {
                Marshal.FreeCoTaskMem(buffer);
            }
        }
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int SHGetKnownFolderPath(in Guid rfid, uint dwFlags, IntPtr hToken, out IntPtr ppszPath);
}
