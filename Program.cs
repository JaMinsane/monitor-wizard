using System.Runtime.InteropServices;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.Windows.AppLifecycle;

namespace MonitorWizard;

/// <summary>
/// Custom entry point (replaces the XAML-generated one) so a second launch is
/// redirected to the running instance before any window or tray icon is created.
/// </summary>
public static class Program
{
    private const string InstanceKey = "MonitorWizard.Main";

    [STAThread]
    private static void Main(string[] args)
    {
        WinRT.ComWrappersSupport.InitializeComWrappers();

        var mainInstance = AppInstance.FindOrRegisterForKey(InstanceKey);

        if (!mainInstance.IsCurrent)
        {
            RedirectTo(mainInstance);
            return;
        }

        mainInstance.Activated += (_, _) => App.ShowMainWindow();

        Application.Start(_ =>
        {
            SynchronizationContext.SetSynchronizationContext(
                new DispatcherQueueSynchronizationContext(DispatcherQueue.GetForCurrentThread()));
            new App();
        });
    }

    private static void RedirectTo(AppInstance mainInstance)
    {
        // Windows only lets the foreground process hand over focus, so grant it before redirecting.
        NativeMethods.AllowSetForegroundWindow(mainInstance.ProcessId);

        var activationArgs = AppInstance.GetCurrent().GetActivatedEventArgs();

        // Run off the STA thread: blocking on the async call here directly could deadlock.
        Task.Run(() => mainInstance.RedirectActivationToAsync(activationArgs).AsTask()).Wait();
    }

    private static class NativeMethods
    {
        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool AllowSetForegroundWindow(uint processId);
    }
}
