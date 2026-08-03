using System.Runtime.InteropServices;
using Microsoft.Windows.AppLifecycle;
using Windows.ApplicationModel.Activation;
using Windows.Storage;

namespace Table.App.Services;

/// <summary>The file paths an activation carries: a share, a shell "open with", or a second launch redirected here.</summary>
internal static class ActivationFiles
{
    /// <summary>Async only because a share has to be reported started and completed to release its UI (<see cref="ShareTarget"/>).</summary>
    public static Task<IReadOnlyList<string>> FromAsync(AppActivationArguments activation) => activation.Data switch
    {
        IShareTargetActivatedEventArgs share => ShareTarget.FilesAsync(share.ShareOperation),
        IFileActivatedEventArgs files => Task.FromResult(Paths(files)),
        ILaunchActivatedEventArgs launch => Task.FromResult(FromCommandLine(launch.Arguments)),
        _ => Task.FromResult<IReadOnlyList<string>>([]),
    };

    private static IReadOnlyList<string> Paths(IFileActivatedEventArgs activation) =>
        activation.Files.OfType<StorageFile>().Select(f => f.Path).ToArray();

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
