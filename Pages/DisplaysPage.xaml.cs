using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using MonitorWizard.Services;
using System.Collections.ObjectModel;

namespace MonitorWizard.Pages;

public sealed partial class DisplaysPage : Page
{
    private readonly MonitorInputSwitcher _monitorInputSwitcher = AppServices.Monitors;

    public ObservableCollection<DisplaySettingsViewModel> Displays { get; } = [];

    public DisplaysPage()
    {
        InitializeComponent();
        Loaded += async (_, _) => await LoadDisplaysAsync();
    }

    private async void RefreshDisplaysButton_Click(object sender, Microsoft.UI.Xaml.RoutedEventArgs e)
    {
        var selectedDeviceId = (DisplaysTabView.SelectedItem as DisplaySettingsViewModel)?.Monitor.DeviceId;

        await LoadDisplaysAsync();

        if (selectedDeviceId is not null)
        {
            var selectedDisplay = Displays.FirstOrDefault(display => display.Monitor.DeviceId == selectedDeviceId);

            if (selectedDisplay is not null)
            {
                DisplaysTabView.SelectedItem = selectedDisplay;
            }
        }

        if (Displays.Count > 0)
        {
            ApplyStatus.Severity = InfoBarSeverity.Informational;
            ApplyStatus.Title = Localizer.Get("DisplaysRefreshedTitle");
            ApplyStatus.Message = Localizer.Get("DisplaysRefreshedMessage");
            ApplyStatus.IsOpen = true;
        }
    }

    private async Task LoadDisplaysAsync()
    {
        SetLoading(true);

        try
        {
            // Monitors can take seconds to answer, so read them off the UI thread.
            ShowDisplays(await Task.Run(() =>
                _monitorInputSwitcher.GetMonitors().Select(_monitorInputSwitcher.GetDisplay).ToList()));
        }
        catch (Exception ex)
        {
            AppServices.Log.Error(Localizer.Format("DisplaysReadFailed", ex.Message));
        }
        finally
        {
            SetLoading(false);
        }
    }

    private void SetLoading(bool isLoading)
    {
        RefreshDisplaysButton.IsEnabled = !isLoading;
        LoadingRing.IsActive = isLoading;
        LoadingPanel.Visibility = isLoading ? Visibility.Visible : Visibility.Collapsed;
        DisplaysTabView.Visibility = isLoading ? Visibility.Collapsed : Visibility.Visible;
    }

    private void ShowDisplays(List<MonitorDisplayInfo> displays)
    {
        Displays.Clear();

        var duplicateNames = displays
            .GroupBy(display => display.Monitor.Name)
            .ToDictionary(group => group.Key, group => group.Count());
        var seenNames = new Dictionary<string, int>();

        foreach (var display in displays)
        {
            seenNames.TryGetValue(display.Monitor.Name, out var seenCount);
            seenNames[display.Monitor.Name] = ++seenCount;

            var tabHeader = duplicateNames[display.Monitor.Name] > 1
                ? $"{display.Monitor.Name} ({seenCount})"
                : display.Monitor.Name;

            if (display.Monitor.IsPrimary)
            {
                tabHeader = Localizer.Format("PrimaryDisplay", tabHeader);
            }

            Displays.Add(new DisplaySettingsViewModel(display, tabHeader));
        }

        if (Displays.Count > 0)
        {
            DisplaysTabView.SelectedIndex = 0;
        }
        else
        {
            ApplyStatus.Severity = InfoBarSeverity.Warning;
            ApplyStatus.Title = Localizer.Get("NoDisplaysTitle");
            ApplyStatus.Message = Localizer.Get("NoDisplaysMessage");
            ApplyStatus.IsOpen = true;
        }
    }

    private async void ApplyButton_Click(object sender, Microsoft.UI.Xaml.RoutedEventArgs e)
    {
        if (sender is not Microsoft.UI.Xaml.FrameworkElement { Tag: DisplaySettingsViewModel displaySettings })
        {
            return;
        }

        ApplyStatus.IsOpen = false;

        var settings = new MonitorDisplaySettings(
            displaySettings.Monitor,
            displaySettings.BrightnessToApply,
            displaySettings.ContrastToApply,
            displaySettings.SharpnessToApply,
            displaySettings.ActiveInputToApply);

        if (!displaySettings.HasPendingChanges)
        {
            ApplyStatus.Severity = InfoBarSeverity.Informational;
            ApplyStatus.Title = Localizer.Get("NoChangesTitle");
            ApplyStatus.Message = Localizer.Format("NoChangesMessage", displaySettings.TabHeader);
            ApplyStatus.IsOpen = true;
            return;
        }

        var result = await Task.Run(() => _monitorInputSwitcher.ApplySettings(settings));

        if (result.Success)
        {
            displaySettings.AcceptAppliedValues();
        }

        if (settings.ActiveInput.HasValue)
        {
            _ = AppServices.Setup.RefreshAsync();
        }

        ApplyStatus.Severity = result.Success
            ? InfoBarSeverity.Success
            : InfoBarSeverity.Error;
        ApplyStatus.Title = result.Success
            ? Localizer.Get("AppliedTitle")
            : Localizer.Get("NotAppliedTitle");
        ApplyStatus.Message = $"{displaySettings.TabHeader}: {result.Message}";
        ApplyStatus.IsOpen = true;
    }
}

public sealed class DisplaySettingsViewModel
{
    private uint? _appliedBrightness;
    private uint? _appliedContrast;
    private uint? _appliedSharpness;
    private InputOption? _appliedInput;

    public DisplaySettingsViewModel(MonitorDisplayInfo display, string tabHeader)
    {
        Monitor = display.Monitor;
        TabHeader = tabHeader;
        Brightness = display.Brightness ?? 50;
        Contrast = display.Contrast ?? 50;
        Sharpness = display.Sharpness ?? 50;
        SupportsBrightness = display.Brightness.HasValue;
        SupportsContrast = display.Contrast.HasValue;
        SupportsSharpness = display.Sharpness.HasValue;
        SupportsActiveInput = display.ActiveInput.HasValue;
        InputOptions = InputSources.ToOptions(display.SupportedInputs, display.ActiveInput);
        SelectedInput = InputOptions.FirstOrDefault(option => option.Input == display.ActiveInput);

        AcceptAppliedValues();
    }

    public ConnectedMonitor Monitor { get; }

    public string TabHeader { get; }

    public double Brightness { get; set; }

    public double Contrast { get; set; }

    public double Sharpness { get; set; }

    public bool SupportsBrightness { get; }

    public bool SupportsContrast { get; }

    public bool SupportsSharpness { get; }

    public bool SupportsActiveInput { get; }

    public List<InputOption> InputOptions { get; }

    public object? SelectedInput { get; set; }

    public uint? BrightnessToApply => GetPendingValue(SupportsBrightness, Brightness, _appliedBrightness);

    public uint? ContrastToApply => GetPendingValue(SupportsContrast, Contrast, _appliedContrast);

    public uint? SharpnessToApply => GetPendingValue(SupportsSharpness, Sharpness, _appliedSharpness);

    public byte? ActiveInputToApply =>
        SelectedInput is InputOption option && option != _appliedInput ? option.Input : null;

    public bool HasPendingChanges =>
        BrightnessToApply.HasValue ||
        ContrastToApply.HasValue ||
        SharpnessToApply.HasValue ||
        ActiveInputToApply.HasValue;

    public void AcceptAppliedValues()
    {
        _appliedBrightness = SupportsBrightness ? (uint)Math.Round(Brightness) : null;
        _appliedContrast = SupportsContrast ? (uint)Math.Round(Contrast) : null;
        _appliedSharpness = SupportsSharpness ? (uint)Math.Round(Sharpness) : null;
        _appliedInput = SelectedInput as InputOption;
    }

    private static uint? GetPendingValue(bool isSupported, double currentValue, uint? appliedValue)
    {
        if (!isSupported || !appliedValue.HasValue)
        {
            return null;
        }

        var roundedValue = (uint)Math.Round(currentValue);

        return roundedValue == appliedValue.Value
            ? null
            : roundedValue;
    }
}
