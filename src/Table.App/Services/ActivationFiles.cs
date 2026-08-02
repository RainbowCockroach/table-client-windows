using System.Runtime.InteropServices;
using Microsoft.Windows.AppLifecycle;
using Windows.ApplicationModel.Activation;
using Windows.Storage;

namespace Table.App.Services;

/// <summary>The file paths an activation carries: a SendTo invocation, a shell "open with", or a second launch redirected here.</summary>
internal static class ActivationFiles
{
    public static IReadOnlyList<string> From(AppActivationArguments activation) => activation.Data switch
    {
        IFileActivatedEventArgs files => files.Files.OfType<StorageFile>().Select(f => f.Path).ToArray(),
        ILaunchActivatedEventArgs launch => FromCommandLine(launch.Arguments),
        _ => [],
    };

    /// <summary>Unpackaged launch activation reports the whole command line, executable included.</summary>
    private static IReadOnlyList<string> FromCommandLine(string? commandLine)
    {
        if (string.IsNullOrWhiteSpace(commandLine))
        {
            return [];
        }

        var tokens = Split(commandLine);
        return tokens.Where(t => !IsThisExecutable(t)).Where(File.Exists).ToArray();
    }

    private static bool IsThisExecutable(string token)
    {
        if (Environment.ProcessPath is not { } self)
        {
            return false;
        }

        try
        {
            return string.Equals(Path.GetFullPath(token), self, StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception e) when (e is ArgumentException or IOException or NotSupportedException)
        {
            return false;
        }
    }

    private static IReadOnlyList<string> Split(string commandLine)
    {
        var argv = CommandLineToArgvW(commandLine, out var count);
        if (argv == IntPtr.Zero)
        {
            return [];
        }

        try
        {
            var tokens = new List<string>(count);
            for (var i = 0; i < count; i++)
            {
                if (Marshal.PtrToStringUni(Marshal.ReadIntPtr(argv, i * IntPtr.Size)) is { Length: > 0 } token)
                {
                    tokens.Add(token);
                }
            }

            return tokens;
        }
        finally
        {
            LocalFree(argv);
        }
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CommandLineToArgvW(string commandLine, out int count);

    [DllImport("kernel32.dll")]
    private static extern IntPtr LocalFree(IntPtr handle);
}
