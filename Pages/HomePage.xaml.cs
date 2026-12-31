using System.Collections.ObjectModel;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using MonitorWizard.Configuration;
using MonitorWizard.Services;

namespace MonitorWizard.Pages;

public sealed record MonitorRow(string Name, string Input, string Status)
{
    // Get-only: the XAML compiler cannot handle init-only properties.
    public string Name { get; } = Name;

    public string Input { get; } = Input;

    public string Status { get; } = Status;
}

public sealed partial class HomePage : Page
{
    private readonly SetupController _setup = AppServices.Setup;
    private readonly AutoSwitchService _autoSwitch = AppServices.AutoSwitch;

    public HomePage()
    {
        InitializeComponent();
        Loaded += HomePage_Loaded;
        Unloaded += HomePage_Unloaded;
    }

    public ObservableCollection<LogEntry> LogEntries => AppServices.Log.Entries;

    public ObservableCollection<MonitorRow> MonitorRows { get; } = [];

    public static Brush GetLevelBrush(LogLevel level) => (Brush)Application.Current.Resources[level switch
    {
        LogLevel.Error => "SystemFillColorCriticalBrush",
        LogLevel.Warning => "SystemFillColorCautionBrush",
        _ => "SystemFillColorAttentionBrush"
    }];

    public static string GetLevelName(LogLevel level) => Localizer.Get(level switch
    {
        LogLevel.Error => "LevelError",
        LogLevel.Warning => "LevelWarning",
        _ => "LevelInfo"
    });

    private void HomePage_Loaded(object sender, RoutedEventArgs e)
    {
        _setup.Changed += UpdateState;
        _autoSwitch.Changed += UpdateState;
        UpdateState();

        if (_setup.ActiveTarget is null)
        {
            _ = _setup.RefreshAsync();
        }
    }

    private void HomePage_Unloaded(object sender, RoutedEventArgs e)
    {
        _setup.Changed -= UpdateState;
        _autoSwitch.Changed -= UpdateState;
    }

    private void UpdateState()
    {
        var settings = AppServices.Settings.Current;
        var isSwitching = _setup.ActiveTarget is not null;

        if (_setup.ActiveTarget is { } target)
        {
            LocationCaption.Text = Localizer.Get("SwitchingToCaption");
            LocationText.Text = settings.GetName(target);
            LocationIcon.Glyph = GetTargetGlyph(target);
        }
        else
        {
            LocationCaption.Text = _setup.Location is SetupLocation.Mixed ? Localizer.Get("SplitCaption") : Localizer.Get("LocationCaption");
            LocationText.Text = _setup.Location switch
            {
                SetupLocation.Pc => settings.PcName,
                SetupLocation.Laptop => settings.LaptopName,
                SetupLocation.Mixed => Localizer.Format("SplitLocation", settings.PcName, settings.LaptopName),
                _ => Localizer.Get("Unknown")
            };
            LocationIcon.Glyph = _setup.Location switch
            {
                SetupLocation.Pc => GetTargetGlyph(SetupTarget.Pc),
                SetupLocation.Laptop => GetTargetGlyph(SetupTarget.Laptop),
                SetupLocation.Mixed => "\uE8AB",
                _ => "\uE9CE"
            };
        }

        // Still clickable while switching, to change your mind.
        SwitchButtonText.Text = Localizer.Format("SwitchTo", settings.GetName(ButtonTarget));
        SwitchProgress.IsActive = isSwitching;

        // When it is unclear where the setup is, offer both ways.
        OtherButton.Content = Localizer.Format("SwitchTo", settings.GetName(SetupController.GetOther(ButtonTarget)));
        OtherButton.Visibility = !isSwitching && _setup.Location is SetupLocation.Mixed or SetupLocation.Unknown
            ? Visibility.Visible
            : Visibility.Collapsed;

        AutoSwitchToggle.IsOn = _autoSwitch.IsRunning;

        MonitorRows.Clear();
        foreach (var monitor in _setup.Monitors)
        {
            MonitorRows.Add(new MonitorRow(
                monitor.Monitor.Name,
                monitor.Input is { } input
                    ? monitor.IsLastKnown
                        ? Localizer.Format("LastKnownInput", InputSources.GetName(input))
                        : InputSources.GetName(input)
                    : Localizer.Get("NoAnswer"),
                isSwitching ? Localizer.Get("Switching")
                    : monitor.ShownTarget is { } shown ? settings.GetName(shown)
                    : monitor.Input is null ? Localizer.Get("Unknown")
                    : Localizer.Get("OtherInput")));
        }
    }

    // Unlike the hotkey, the button says where it goes, so it can always offer the way back.
    private SetupTarget ButtonTarget =>
        _setup.ActiveTarget is { } active ? SetupController.GetOther(active) : _setup.NextTarget;

    private static string GetTargetGlyph(SetupTarget target) => target == SetupTarget.Pc ? "\uE977" : "\uE7F8";

    private async void SwitchButton_Click(object sender, RoutedEventArgs e) =>
        await _setup.SwitchAsync(ButtonTarget, Localizer.Get("NavHome"));

    private async void OtherButton_Click(object sender, RoutedEventArgs e) =>
        await _setup.SwitchAsync(SetupController.GetOther(ButtonTarget), Localizer.Get("NavHome"));

    private async void RefreshButton_Click(object sender, RoutedEventArgs e)
    {
        RefreshButton.IsEnabled = false;
        await _setup.RefreshAsync();
        RefreshButton.IsEnabled = true;
    }

    private void AutoSwitchToggle_Toggled(object sender, RoutedEventArgs e)
    {
        _autoSwitch.SetEnabled(AutoSwitchToggle.IsOn);

        // Reflect the real state if it could not start.
        AutoSwitchToggle.IsOn = _autoSwitch.IsRunning;
    }
}
