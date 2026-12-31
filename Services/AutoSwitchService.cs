using Microsoft.UI.Dispatching;
using Microsoft.Windows.System.Power;
using MonitorWizard.Configuration;

namespace MonitorWizard.Services;

/// <summary>
/// Follows the physical USB switch: when the reference device arrives, the setup moves to the
/// PC; when it leaves, to the laptop. Runs on the UI thread.
/// </summary>
public sealed class AutoSwitchService : IDisposable
{
    private static readonly TimeSpan SettleTime = TimeSpan.FromMilliseconds(700);
    private static readonly TimeSpan ResumeSettleTime = TimeSpan.FromSeconds(8);

    private readonly SettingsStore _settings;
    private readonly ActivityLog _log;
    private readonly SetupController _setup;
    private readonly DispatcherQueue _dispatcher;
    private readonly DispatcherQueueTimer _settleTimer;

    private UsbDeviceWatcher? _watcher;
    private bool _wasConnected;
    private DateTime _resumeQuietUntil;

    public AutoSwitchService(
        SettingsStore settings, ActivityLog log, SetupController setup, DispatcherQueue dispatcher)
    {
        _settings = settings;
        _log = log;
        _setup = setup;
        _dispatcher = dispatcher;
        _settleTimer = dispatcher.CreateTimer();
        _settleTimer.IsRepeating = false;
        _settleTimer.Tick += (_, _) => CheckDevice();
    }

    public event Action? Changed;

    public bool IsRunning => _watcher is not null;

    /// <summary>Starts at launch if the user left it on. Never switches by itself.</summary>
    public void Initialize()
    {
        try
        {
            PowerManager.SystemSuspendStatusChanged += OnSuspendStatusChanged;
        }
        catch (Exception ex)
        {
            _log.Debug($"Sleep notifications are not available: {ex.Message}");
        }

        if (_settings.Current.AutoSwitchEnabled)
        {
            Start();
        }
    }

    public void SetEnabled(bool isEnabled)
    {
        if (isEnabled == IsRunning)
        {
            return;
        }

        if (isEnabled)
        {
            Start();
        }
        else
        {
            Stop();
            _log.Info(Localizer.Get("AutoSwitchOff"));
        }

        _settings.Current.AutoSwitchEnabled = isEnabled;
        _settings.Save();
        Changed?.Invoke();
    }

    /// <summary>Call after choosing another reference device.</summary>
    public void Restart()
    {
        if (IsRunning)
        {
            Stop();
            Start();
            Changed?.Invoke();
        }
    }

    public void Dispose()
    {
        PowerManager.SystemSuspendStatusChanged -= OnSuspendStatusChanged;
        Stop();
    }

    private void Start()
    {
        try
        {
            _wasConnected = UsbDevices.IsConnected(_settings.Current.UsbDeviceId);
            _watcher = new UsbDeviceWatcher();
            _watcher.DevicesChanged += OnDevicesChanged;
            _log.Info(Localizer.Format("AutoSwitchOn", _settings.Current.UsbDeviceName));
        }
        catch (Exception ex)
        {
            _log.Error(Localizer.Format("AutoSwitchFailed", ex.Message));
        }
    }

    private void Stop()
    {
        _settleTimer.Stop();
        _watcher?.Dispose();
        _watcher = null;
    }

    private void OnDevicesChanged() => _dispatcher.TryEnqueue(RestartSettleTimer);

    // USB devices drop and return around sleep, so wait longer and then compare with before.
    private void OnSuspendStatusChanged(object? sender, object e)
    {
        var status = PowerManager.SystemSuspendStatus;

        _dispatcher.TryEnqueue(() =>
        {
            _log.Debug($"Power: {status}.");
            _resumeQuietUntil = DateTime.UtcNow + ResumeSettleTime;
            RestartSettleTimer();
        });
    }

    private void RestartSettleTimer()
    {
        if (!IsRunning)
        {
            return;
        }

        var quietTime = _resumeQuietUntil - DateTime.UtcNow;
        _settleTimer.Stop();
        _settleTimer.Interval = quietTime > SettleTime ? quietTime : SettleTime;
        _settleTimer.Start();
    }

    private async void CheckDevice()
    {
        if (!IsRunning)
        {
            return;
        }

        bool isConnected;

        try
        {
            isConnected = UsbDevices.IsConnected(_settings.Current.UsbDeviceId);
        }
        catch (InvalidOperationException ex)
        {
            _log.Warning(ex.Message);
            return;
        }

        if (isConnected == _wasConnected)
        {
            _log.Debug("USB changed, but the reference device did not.");
            return;
        }

        _wasConnected = isConnected;

        await _setup.SwitchAsync(
            isConnected ? SetupTarget.Pc : SetupTarget.Laptop,
            Localizer.Format(isConnected ? "DeviceConnected" : "DeviceDisconnected", _settings.Current.UsbDeviceName));
    }
}
