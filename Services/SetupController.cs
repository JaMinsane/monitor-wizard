using System.Collections.Concurrent;
using System.Diagnostics;
using MonitorWizard.Configuration;

namespace MonitorWizard.Services;

public enum SetupLocation
{
    /// <summary>Not read yet, or no monitor is on a known input.</summary>
    Unknown,
    Pc,
    Laptop,
    Mixed
}

/// <param name="Input">Active input, or null when the monitor has never answered.</param>
/// <param name="IsLastKnown">The monitor did not answer now, so this is its previous reading.</param>
/// <param name="ShownTarget">Computer plugged into that input, if known.</param>
public sealed record MonitorState(ConnectedMonitor Monitor, byte? Input, bool IsLastKnown, SetupTarget? ShownTarget);

/// <summary>
/// Moves the whole setup (every monitor) between computers. The Home button, hotkey, tray and
/// USB switch all go through here. Public members must be called from the UI thread.
/// </summary>
public sealed class SetupController(SettingsStore settings, ActivityLog log, MonitorInputSwitcher monitors)
{
    private static readonly TimeSpan SwitchTimeout = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan SettleTime = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan PollInterval = TimeSpan.FromMilliseconds(400);
    private static readonly TimeSpan RetryDelay = TimeSpan.FromMilliseconds(300);
    private static readonly TimeSpan RecheckDelay = TimeSpan.FromSeconds(4);

    // The Samsung goes silent for about 3 s at a time, even when it works fine.
    private static readonly TimeSpan ReadTimeout = TimeSpan.FromSeconds(6);
    private static readonly TimeSpan ToggleReadTimeout = TimeSpan.FromMilliseconds(600);

    private readonly ConcurrentDictionary<string, byte> _lastInputs = new();

    private CancellationTokenSource? _currentSwitch;
    private int _version;
    private bool _isTogglePending;

    // At least one monitor already reached ActiveTarget.
    private bool _hasArrival;

    // Target of the last switch that left a monitor behind, until the monitors agree again.
    private SetupTarget? _unfinishedTarget;

    public event Action? Changed;

    public IReadOnlyList<MonitorState> Monitors { get; private set; } = [];

    /// <summary>Where the setup is heading while a switch runs; otherwise null.</summary>
    public SetupTarget? ActiveTarget { get; private set; }

    public SetupLocation Location
    {
        get
        {
            var shown = Monitors.Select(monitor => monitor.ShownTarget).OfType<SetupTarget>().Distinct().ToList();

            return shown switch
            {
                [] => SetupLocation.Unknown,
                [SetupTarget.Pc] => SetupLocation.Pc,
                [SetupTarget.Laptop] => SetupLocation.Laptop,
                _ => SetupLocation.Mixed
            };
        }
    }

    /// <summary>
    /// Where the hotkey and tray go. Normally the other computer, but when only some monitors
    /// have changed it finishes the job, so pressing again never undoes a slow switch.
    /// </summary>
    public SetupTarget NextTarget
    {
        get
        {
            if (ActiveTarget is { } active)
            {
                return _hasArrival ? active : GetOther(active);
            }

            return Location switch
            {
                SetupLocation.Pc => SetupTarget.Laptop,
                SetupLocation.Mixed => _unfinishedTarget ?? SetupTarget.Pc,
                _ => SetupTarget.Pc
            };
        }
    }

    public static SetupTarget GetOther(SetupTarget target) =>
        target == SetupTarget.Pc ? SetupTarget.Laptop : SetupTarget.Pc;

    public async Task ToggleAsync(string trigger)
    {
        if (_isTogglePending)
        {
            return;
        }

        if (ActiveTarget is null)
        {
            // The monitors' own buttons can change inputs, so trust them and not the last command.
            _isTogglePending = true;

            try
            {
                await RefreshAsync(ToggleReadTimeout);
            }
            finally
            {
                _isTogglePending = false;
            }
        }

        await SwitchAsync(NextTarget, trigger);
    }

    /// <summary>Moves every monitor. A newer call replaces the one in progress.</summary>
    public async Task SwitchAsync(SetupTarget target, string trigger)
    {
        _currentSwitch?.Cancel();

        using var cancellation = new CancellationTokenSource();
        var token = cancellation.Token;
        var version = ++_version;
        var targetName = settings.Current.GetName(target);

        // Split monitors mean one is already there; a repeated request keeps its progress.
        _hasArrival = ActiveTarget is null ? Location == SetupLocation.Mixed : _hasArrival && ActiveTarget == target;
        _currentSwitch = cancellation;
        ActiveTarget = target;
        Changed?.Invoke();
        log.Info(Localizer.Format("LogSwitching", targetName, trigger));

        try
        {
            var connected = await Task.Run(monitors.GetMonitors);
            token.ThrowIfCancellationRequested();

            if (connected.Count == 0)
            {
                log.Error(Localizer.Get("LogNoMonitors"));
                return;
            }

            var results = await Task.WhenAll(connected.Select(monitor => SwitchMonitorAsync(monitor, target, token)));

            token.ThrowIfCancellationRequested();
            _unfinishedTarget = target;

            if (results.All(success => success))
            {
                _unfinishedTarget = null;
                log.Info(Localizer.Format("LogSwitched", targetName));
            }
        }
        catch (OperationCanceledException)
        {
            log.Debug($"Switch to {targetName} was replaced by a newer one.");
        }
        catch (Exception ex)
        {
            log.Error(Localizer.Format("LogSwitchFailed", targetName, ex.Message));
        }
        finally
        {
            if (version == _version)
            {
                _currentSwitch = null;
                ActiveTarget = null;
                Changed?.Invoke();
            }
        }

        if (version == _version)
        {
            await RefreshAsync();
            _ = RecheckAsync(target, version);
        }
    }

    /// <summary>Reads the real state from the monitors.</summary>
    public Task RefreshAsync() => RefreshAsync(ReadTimeout);

    private async Task RefreshAsync(TimeSpan timeout)
    {
        var version = _version;

        try
        {
            var states = await Task.Run(async () =>
                await Task.WhenAll(monitors.GetMonitors().Select(monitor => ReadStateAsync(monitor, timeout))));

            // A switch that started meanwhile makes this reading obsolete.
            if (version == _version)
            {
                Monitors = states;

                if (Location is SetupLocation.Pc or SetupLocation.Laptop)
                {
                    _unfinishedTarget = null;
                }

                Changed?.Invoke();
            }
        }
        catch (Exception ex)
        {
            log.Error(Localizer.Format("LogStatusFailed", ex.Message));
        }
    }

    private async Task<MonitorState> ReadStateAsync(ConnectedMonitor monitor, TimeSpan timeout)
    {
        var elapsed = Stopwatch.StartNew();
        var input = ReadInput(monitor);

        while (input is null && elapsed.Elapsed < timeout)
        {
            await Task.Delay(RetryDelay).ConfigureAwait(false);
            input = ReadInput(monitor);
        }

        var isLastKnown = input is null && _lastInputs.ContainsKey(monitor.DeviceId);
        if (isLastKnown)
        {
            input = _lastInputs[monitor.DeviceId];
        }

        var profile = settings.Current.FindProfile(monitor.HardwareId);
        SetupTarget? shown = input switch
        {
            null => null,
            _ when input == profile?.PcInput => SetupTarget.Pc,
            _ when input == profile?.LaptopInput => SetupTarget.Laptop,
            _ => null
        };

        log.Debug($"{monitor.Name}: {(isLastKnown ? "no answer, last known" : "reads")} {FormatInput(input)}.");
        return new MonitorState(monitor, input, isLastKnown, shown);
    }

    private byte? ReadInput(ConnectedMonitor monitor)
    {
        var input = monitors.ReadInput(monitor);

        if (input is { } value)
        {
            _lastInputs[monitor.DeviceId] = value;
        }

        return input;
    }

    private async Task<bool> SwitchMonitorAsync(ConnectedMonitor monitor, SetupTarget target, CancellationToken token)
    {
        if (settings.Current.FindProfile(monitor.HardwareId)?.GetInput(target) is not { } input)
        {
            log.Warning(Localizer.Format("LogNoInput", monitor.Name, settings.Current.GetName(target)));
            return false;
        }

        var arrived = await Task.Run(() => SwitchMonitorAsync(monitor, input, token), token);

        if (arrived && !token.IsCancellationRequested)
        {
            _hasArrival = true;
            Changed?.Invoke();
        }

        return arrived;
    }

    // The Samsung often ignores or rejects commands while it shows the other computer,
    // so keep sending until it reports the input we asked for.
    private async Task<bool> SwitchMonitorAsync(ConnectedMonitor monitor, byte input, CancellationToken token)
    {
        var elapsed = Stopwatch.StartNew();
        var inputName = InputSources.GetName(input);

        if (ReadInput(monitor) == input)
        {
            log.Debug($"{monitor.Name}: already on {inputName}.");
            return true;
        }

        for (var attempt = 1; elapsed.Elapsed < SwitchTimeout; attempt++)
        {
            token.ThrowIfCancellationRequested();

            var sent = monitors.SendInput(monitor, input);
            log.Debug($"{monitor.Name}: attempt {attempt}, {FormatInput(input)} {(sent ? "sent" : "rejected")}.");

            if (!sent)
            {
                await Task.Delay(RetryDelay, token);
                continue;
            }

            var settle = Stopwatch.StartNew();

            while (settle.Elapsed < SettleTime)
            {
                await Task.Delay(PollInterval, token);

                if (ReadInput(monitor) == input)
                {
                    log.Info(Localizer.Format("LogMonitorSwitched", monitor.Name, inputName, elapsed.Elapsed.TotalSeconds));
                    return true;
                }
            }
        }

        log.Error(Localizer.Format("LogMonitorFailed", monitor.Name, inputName));
        return false;
    }

    // Monitors with automatic input selection can jump back when there is no signal.
    private async Task RecheckAsync(SetupTarget target, int version)
    {
        var expected = Monitors.Where(state => state.ShownTarget == target).Select(state => state.Monitor.DeviceId).ToHashSet();
        await Task.Delay(RecheckDelay);

        if (version != _version)
        {
            return;
        }

        await RefreshAsync();

        if (version != _version)
        {
            return;
        }

        foreach (var state in Monitors.Where(state =>
            expected.Contains(state.Monitor.DeviceId) && state is { IsLastKnown: false, Input: not null } && state.ShownTarget != target))
        {
            log.Warning(Localizer.Format(
                "LogWentBack",
                state.Monitor.Name,
                InputSources.GetName(state.Input!.Value),
                settings.Current.GetName(target)));
        }
    }

    private static string FormatInput(byte? input) =>
        input is { } value ? $"{InputSources.GetName(value)} (0x{value:X2})" : "no answer";
}
