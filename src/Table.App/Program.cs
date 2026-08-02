using System.Runtime.InteropServices;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.Windows.AppLifecycle;
using Table.Core.Transfer;

namespace Table.App;

/// <summary>Replaces the XAML-generated entry point so the single instance is claimed before any UI exists (client DESIGN §6).</summary>
public static class Program
{
    private const string InstanceKey = "table.desktop";

    [STAThread]
    private static void Main()
    {
        var owner = AppInstance.FindOrRegisterForKey(InstanceKey);
        if (!owner.IsCurrent)
        {
            RedirectTo(owner);
            return;
        }

        LocalPaths.MigrateLegacyStateDirectory();

        WinRT.ComWrappersSupport.InitializeComWrappers();
        Application.Start(parameters =>
        {
            SynchronizationContext.SetSynchronizationContext(
                new DispatcherQueueSynchronizationContext(DispatcherQueue.GetForCurrentThread()));
            _ = new App();
        });
    }

    /// <summary>
    /// Hands this launch's arguments to the running app and exits. The wait has to pump COM —
    /// the redirect is an out-of-process call that calls back into this apartment, so a plain
    /// <c>Task.Wait</c> on the STA thread deadlocks.
    /// </summary>
    private static void RedirectTo(AppInstance owner)
    {
        var activation = AppInstance.GetCurrent().GetActivatedEventArgs();
        var redirected = CreateEvent(IntPtr.Zero, manualReset: true, initialState: false, null);

        _ = Task.Run(() =>
        {
            owner.RedirectActivationToAsync(activation).AsTask().Wait();
            SetEvent(redirected);
        });

        _ = CoWaitForMultipleObjects(0, uint.MaxValue, 1, [redirected], out _);
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CreateEvent(IntPtr attributes, bool manualReset, bool initialState, string? name);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetEvent(IntPtr handle);

    [DllImport("ole32.dll")]
    private static extern uint CoWaitForMultipleObjects(uint flags, uint timeout, ulong count, IntPtr[] handles, out uint index);
}
