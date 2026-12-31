using Microsoft.UI.Dispatching;
using MonitorWizard.Configuration;

namespace MonitorWizard.Services;

/// <summary>Shared services. First use must be on the UI thread.</summary>
public static class AppServices
{
    private static readonly DispatcherQueue Dispatcher = DispatcherQueue.GetForCurrentThread();

    public static SettingsStore Settings { get; } = new();

    public static ActivityLog Log { get; } = new(Settings, Dispatcher);

    public static MonitorInputSwitcher Monitors { get; } = new();

    public static SetupController Setup { get; } = new(Settings, Log, Monitors);

    public static AutoSwitchService AutoSwitch { get; } = new(Settings, Log, Setup, Dispatcher);
}
