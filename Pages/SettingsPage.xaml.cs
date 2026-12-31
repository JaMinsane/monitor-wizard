using System.Collections.ObjectModel;
using System.Diagnostics;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using MonitorWizard.Configuration;
using MonitorWizard.Services;

namespace MonitorWizard.Pages;

public sealed partial class SettingsPage : Page
{
    private const int CaptureSeconds = 15;

    private readonly SettingsStore _store = AppServices.Settings;
    private bool _isLoading = true;

    public SettingsPage()
    {
        InitializeComponent();
        Loaded += SettingsPage_Loaded;
        Unloaded += (_, _) => AppServices.AutoSwitch.Changed -= UpdateAutoSwitch;
    }

    public ObservableCollection<MonitorInputsViewModel> MonitorInputs { get; } = [];

    private async void SettingsPage_Loaded(object sender, RoutedEventArgs e)
    {
        var settings = _store.Current;

        AppServices.AutoSwitch.Changed += UpdateAutoSwitch;
        LoadLanguages();
        PcNameBox.Text = settings.PcName;
        LaptopNameBox.Text = settings.LaptopName;
        DebugLogToggle.IsOn = settings.DebugFileLogging;
        UpdateAutoSwitch();
        UpdateCaptureButtons();
        UpdateLogInfo();

        try
        {
            await LoadUsbDevicesAsync();
            _isLoading = false;
            await LoadMonitorsAsync();
        }
        catch (Exception ex)
        {
            ShowStatus(InfoBarSeverity.Error, Localizer.Format("DevicesFailed", ex.Message));
        }
        finally
        {
            _isLoading = false;
        }
    }

    private void LoadLanguages()
    {
        // Each language is shown in its own name, so it can be found from any other.
        List<LanguageOption> languages =
        [
            new(string.Empty, Localizer.Get("LanguageWindows")),
            new(Localizer.English, "English"),
            new(Localizer.Spanish, "Español")
        ];

        LanguageBox.ItemsSource = languages;
        LanguageBox.SelectedItem =
            languages.FirstOrDefault(language => language.Code == _store.Current.Language) ?? languages[0];
    }

    private void LanguageBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (LanguageBox.SelectedItem is not LanguageOption language || language.Code == _store.Current.Language)
        {
            return;
        }

        _store.Current.Language = language.Code;
        Localizer.SetLanguage(language.Code);
        _store.Save();
    }

    private async Task LoadUsbDevicesAsync()
    {
        var devices = await Task.Run(UsbDevices.GetConnected);
        var selected = devices.FirstOrDefault(device => device.Id == _store.Current.UsbDeviceId);

        if (selected is null)
        {
            // The reference device is with the other computer right now.
            selected = new UsbDevice(_store.Current.UsbDeviceId, _store.Current.UsbDeviceName);
            devices.Insert(0, selected);
        }

        UsbDeviceBox.ItemsSource = devices;
        UsbDeviceBox.SelectedItem = selected;
    }

    private async Task LoadMonitorsAsync()
    {
        MonitorsProgress.IsActive = true;
        MonitorsProgress.Visibility = Visibility.Visible;

        try
        {
            var connected = await Task.Run(() => AppServices.Monitors.GetMonitors()
                .DistinctBy(monitor => monitor.HardwareId)
                .Select(monitor => (Monitor: monitor, Inputs: AppServices.Monitors.GetSupportedInputs(monitor)))
                .ToList());

            MonitorInputs.Clear();

            foreach (var (monitor, inputs) in connected)
            {
                MonitorInputs.Add(new MonitorInputsViewModel(_store, monitor.HardwareId, monitor.Name, inputs));
            }

            foreach (var profile in _store.Current.Monitors.Where(profile =>
                connected.All(item => item.Monitor.HardwareId != profile.HardwareId)))
            {
                MonitorInputs.Add(new MonitorInputsViewModel(
                    _store,
                    profile.HardwareId,
                    Localizer.Format("NotConnected", profile.Name),
                    InputSources.GetDefaults(profile.HardwareId)));
            }
        }
        finally
        {
            MonitorsProgress.IsActive = false;
            MonitorsProgress.Visibility = Visibility.Collapsed;
        }
    }

    private async void NameBox_LostFocus(object sender, RoutedEventArgs e)
    {
        var settings = _store.Current;
        var pcName = PcNameBox.Text.Trim();
        var laptopName = LaptopNameBox.Text.Trim();

        if (pcName.Length == 0 || laptopName.Length == 0)
        {
            PcNameBox.Text = settings.PcName;
            LaptopNameBox.Text = settings.LaptopName;
            return;
        }

        if (pcName == settings.PcName && laptopName == settings.LaptopName)
        {
            return;
        }

        settings.PcName = pcName;
        settings.LaptopName = laptopName;
        _store.Save();
        UpdateCaptureButtons();
        await LoadMonitorsAsync();
    }

    private async void CapturePcButton_Click(object sender, RoutedEventArgs e) => await CaptureAsync(SetupTarget.Pc);

    private async void CaptureLaptopButton_Click(object sender, RoutedEventArgs e) => await CaptureAsync(SetupTarget.Laptop);

    private async Task CaptureAsync(SetupTarget target)
    {
        var name = _store.Current.GetName(target);
        LanguageBox.IsEnabled = CapturePcButton.IsEnabled = CaptureLaptopButton.IsEnabled = false;

        try
        {
            for (var seconds = CaptureSeconds; seconds > 0; seconds--)
            {
                ShowStatus(InfoBarSeverity.Informational, Localizer.Format("CaptureCountdown", name, seconds));
                await Task.Delay(1000);
            }

            await AppServices.Setup.RefreshAsync();

            var saved = new List<string>();
            var skipped = new List<string>();

            foreach (var state in AppServices.Setup.Monitors)
            {
                var profile = _store.Current.GetOrAddProfile(state.Monitor.HardwareId, state.Monitor.Name);
                var otherInput = target == SetupTarget.Pc ? profile.LaptopInput : profile.PcInput;

                // The same input for both computers would make them impossible to tell apart.
                if (state.IsLastKnown || state.Input is not { } input || input == otherInput)
                {
                    skipped.Add(state.Monitor.Name);
                    continue;
                }

                profile.SetInput(target, input);
                saved.Add($"{state.Monitor.Name}: {InputSources.GetName(input)}");
            }

            _store.Save();
            await AppServices.Setup.RefreshAsync();
            await LoadMonitorsAsync();

            var message = saved.Count > 0
                ? Localizer.Format("CaptureSaved", name, string.Join(", ", saved))
                : Localizer.Get("CaptureNothing");
            if (skipped.Count > 0)
            {
                message += " " + Localizer.Format("CaptureSkipped", string.Join(", ", skipped));
            }

            ShowStatus(skipped.Count > 0 ? InfoBarSeverity.Warning : InfoBarSeverity.Success, message);
        }
        catch (Exception ex)
        {
            ShowStatus(InfoBarSeverity.Error, Localizer.Format("CaptureFailed", ex.Message));
        }
        finally
        {
            LanguageBox.IsEnabled = CapturePcButton.IsEnabled = CaptureLaptopButton.IsEnabled = true;
        }
    }

    private void UpdateCaptureButtons()
    {
        CapturePcButton.Content = Localizer.Format("SaveAs", _store.Current.PcName);
        CaptureLaptopButton.Content = Localizer.Format("SaveAs", _store.Current.LaptopName);
    }

    private void UpdateAutoSwitch() => AutoSwitchToggle.IsOn = AppServices.AutoSwitch.IsRunning;

    private void AutoSwitchToggle_Toggled(object sender, RoutedEventArgs e)
    {
        AppServices.AutoSwitch.SetEnabled(AutoSwitchToggle.IsOn);
        UpdateAutoSwitch();
    }

    private void UsbDeviceBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_isLoading || UsbDeviceBox.SelectedItem is not UsbDevice device || device.Id == _store.Current.UsbDeviceId)
        {
            return;
        }

        _store.Current.UsbDeviceId = device.Id;
        _store.Current.UsbDeviceName = device.Name;
        _store.Save();
        AppServices.AutoSwitch.Restart();
    }

    private void DebugLogToggle_Toggled(object sender, RoutedEventArgs e)
    {
        if (_store.Current.DebugFileLogging != DebugLogToggle.IsOn)
        {
            _store.Current.DebugFileLogging = DebugLogToggle.IsOn;
            _store.Save();
        }

        UpdateLogInfo();
    }

    private void UpdateLogInfo()
    {
        var size = AppServices.Log.GetFileSize();
        var sizeText = size == 0 ? Localizer.Get("NoLogs") : Localizer.Format("LogSize", Math.Max(1, size / 1024));

        DebugLogInfo.Text = _store.Current.DebugFileLogging
            ? Localizer.Format("LogsOn", sizeText)
            : Localizer.Format("LogsOff", sizeText);
        DeleteLogsButton.IsEnabled = size > 0;
    }

    private void OpenLogsButton_Click(object sender, RoutedEventArgs e)
    {
        Directory.CreateDirectory(ActivityLog.LogFolder);
        Process.Start(new ProcessStartInfo(ActivityLog.LogFolder) { UseShellExecute = true });
    }

    private void DeleteLogsButton_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            AppServices.Log.DeleteFiles();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            ShowStatus(InfoBarSeverity.Error, Localizer.Format("DeleteLogsFailed", ex.Message));
        }

        UpdateLogInfo();
    }

    private void ShowStatus(InfoBarSeverity severity, string message)
    {
        Status.Severity = severity;
        Status.Message = message;
        Status.IsOpen = true;
    }
}

public sealed record LanguageOption(string Code, string Name)
{
    // Get-only: the XAML compiler cannot handle init-only properties.
    public string Code { get; } = Code;

    public string Name { get; } = Name;

    public override string ToString() => Name;
}

public sealed class MonitorInputsViewModel
{
    private readonly SettingsStore _store;
    private readonly string _hardwareId;

    public MonitorInputsViewModel(SettingsStore store, string hardwareId, string name, IReadOnlyList<byte> inputs)
    {
        _store = store;
        _hardwareId = hardwareId;
        Name = name;

        var profile = store.Current.FindProfile(hardwareId);
        Options = InputSources.ToOptions(inputs, profile?.PcInput, profile?.LaptopInput);
    }

    public string Name { get; }

    public string PcName => _store.Current.PcName;

    public string LaptopName => _store.Current.LaptopName;

    public List<InputOption> Options { get; }

    public object? PcInput
    {
        get => Get(SetupTarget.Pc);
        set => Set(SetupTarget.Pc, value);
    }

    public object? LaptopInput
    {
        get => Get(SetupTarget.Laptop);
        set => Set(SetupTarget.Laptop, value);
    }

    private InputOption? Get(SetupTarget target)
    {
        var input = _store.Current.FindProfile(_hardwareId)?.GetInput(target);
        return Options.FirstOrDefault(option => option.Input == input);
    }

    private void Set(SetupTarget target, object? value)
    {
        // The ComboBox reports null while it is being built or removed.
        if (value is not InputOption option || option == Get(target))
        {
            return;
        }

        _store.Current.GetOrAddProfile(_hardwareId, Name).SetInput(target, option.Input);
        _store.Save();
    }
}
