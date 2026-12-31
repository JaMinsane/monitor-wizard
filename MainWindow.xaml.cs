using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Imaging;
using H.NotifyIcon;
using H.NotifyIcon.Core;
using MonitorWizard.Pages;
using MonitorWizard.Services;
using System.Runtime.InteropServices;
using System.Windows.Input;
using WinRT.Interop;

// To learn more about WinUI, the WinUI project structure,
// and more about our project templates, see: http://aka.ms/winui-project-info.

namespace MonitorWizard;

public sealed partial class MainWindow : Window
{
    private GlobalHotKey? _toggleHotKey;
    private TaskbarIcon? _trayIcon;
    private MenuFlyoutItem? _openMenuItem;
    private MenuFlyoutItem? _switchMenuItem;
    private MenuFlyoutItem? _exitMenuItem;
    private ToggleMenuFlyoutItem? _autoSwitchMenuItem;
    private bool _isExiting;

    // Lives as long as the app, so it is never released.
    private readonly IntPtr _notificationIcon =
        LoadLargeIcon(Path.Combine(AppContext.BaseDirectory, "Assets", "AppIcon.ico"));

    public ICommand OpenWindowCommand { get; }
    public ICommand SwitchSetupCommand { get; }
    public ICommand ToggleAutoSwitchCommand { get; }
    public ICommand ExitCommand { get; }

    public MainWindow()
    {
        OpenWindowCommand = new RelayCommand(ShowAndFocus);
        SwitchSetupCommand = new RelayCommand(() => _ = AppServices.Setup.ToggleAsync(Localizer.Get("TrayTrigger")));
        ToggleAutoSwitchCommand = new RelayCommand(() =>
            AppServices.AutoSwitch.SetEnabled(!AppServices.AutoSwitch.IsRunning));
        ExitCommand = new RelayCommand(ExitFromTray);

        InitializeComponent();
        InitializeTrayIcon();

        ExtendsContentIntoTitleBar = true;
        SetTitleBar(AppTitleBar);
        AppWindow.TitleBar.PreferredHeightOption = TitleBarHeightOption.Tall;
        AppWindow.SetIcon("Assets/AppIcon.ico");
        NavFrame.Navigate(typeof(HomePage));

        if (AppServices.Settings.LoadError is { } loadError)
        {
            AppServices.Log.Warning(Localizer.Format("SettingsLoadFailed", loadError));
        }

        _toggleHotKey = new GlobalHotKey(this, () => _ = AppServices.Setup.ToggleAsync("Ctrl+Alt+F12"));
        if (!_toggleHotKey.Register())
        {
            AppServices.Log.Error(Localizer.Get("HotKeyFailed"));
        }

        AppServices.Setup.Changed += UpdateTray;
        AppServices.AutoSwitch.Changed += UpdateTray;
        AppServices.Settings.Changed += UpdateTray;
        AppServices.AutoSwitch.Initialize();
        Localizer.LanguageChanged += OnLanguageChanged;
        NavView.Loaded += (_, _) => UpdateTexts();
        UpdateTexts();

        AppWindow.Closing += AppWindow_Closing;
        Closed += MainWindow_Closed;
    }

    private void AppWindow_Closing(AppWindow sender, AppWindowClosingEventArgs args)
    {
        if (_isExiting)
        {
            return;
        }

        args.Cancel = true;
        this.Hide();
        ShowBackgroundNotification();
        AppServices.Log.Debug("Window hidden to the tray.");
    }

    // Closing only hides the window, so tell the user the app is still there.
    private void ShowBackgroundNotification()
    {
        if (_trayIcon is not { IsCreated: true } trayIcon)
        {
            return;
        }

        try
        {
            trayIcon.ShowNotification(
                Localizer.Get("BackgroundTitle"),
                Localizer.Get(AppServices.AutoSwitch.IsRunning ? "BackgroundAutoSwitch" : "BackgroundMessage"),
                customIconHandle: _notificationIcon == IntPtr.Zero ? null : _notificationIcon,
                largeIcon: true,
                sound: false);
        }
        catch (Exception ex)
        {
            AppServices.Log.Debug($"Notification failed: {ex.Message}");
        }
    }

    private void TrayIcon_MouseEventReceived(object? sender, MessageWindow.MouseEventReceivedEventArgs e)
    {
        if (e.MouseEvent == MouseEvent.BalloonToolTipClicked)
        {
            DispatcherQueue.TryEnqueue(ShowAndFocus);
        }
    }

    private void MainWindow_Closed(object sender, WindowEventArgs args)
    {
        AppWindow.Closing -= AppWindow_Closing;
        Localizer.LanguageChanged -= OnLanguageChanged;
        AppServices.Setup.Changed -= UpdateTray;
        AppServices.AutoSwitch.Changed -= UpdateTray;
        AppServices.Settings.Changed -= UpdateTray;
        AppServices.AutoSwitch.Dispose();

        if (_trayIcon is not null)
        {
            _trayIcon.Dispose();
            _trayIcon = null;
        }

        _toggleHotKey?.Dispose();
        _toggleHotKey = null;
    }

    private void OnLanguageChanged()
    {
        // Deferred because the request comes from a control on the page being replaced.
        DispatcherQueue.TryEnqueue(() =>
        {
            UpdateTexts();

            // Pages take their texts when created, so open the current one again.
            NavFrame.Navigate(NavFrame.CurrentSourcePageType);
            NavFrame.BackStack.RemoveAt(NavFrame.BackStack.Count - 1);
        });
    }

    private void UpdateTexts()
    {
        HomeItem.Content = Localizer.Get("NavHome");
        DisplaysItem.Content = Localizer.Get("NavDisplays");
        AboutItem.Content = Localizer.Get("NavAbout");

        // The Settings entry belongs to NavigationView and exists only once it has loaded.
        if (NavView.SettingsItem is NavigationViewItem settingsItem)
        {
            settingsItem.Content = Localizer.Get("NavSettings");
        }

        _openMenuItem?.Text = Localizer.Get("TrayOpen");
        _autoSwitchMenuItem?.Text = Localizer.Get("TrayAutoSwitch");
        _exitMenuItem?.Text = Localizer.Get("TrayExit");
        UpdateTray();
    }

    private void UpdateTray()
    {
        var setup = AppServices.Setup;
        var settings = AppServices.Settings.Current;

        if (_switchMenuItem is not null)
        {
            _switchMenuItem.Text = Localizer.Format("SwitchTo", settings.GetName(setup.NextTarget));
        }

        if (_autoSwitchMenuItem is not null)
        {
            _autoSwitchMenuItem.IsChecked = AppServices.AutoSwitch.IsRunning;
        }

        if (_trayIcon is not null)
        {
            _trayIcon.ToolTipText = $"Monitor Wizard - {setup.Location switch
            {
                SetupLocation.Pc => settings.PcName,
                SetupLocation.Laptop => settings.LaptopName,
                SetupLocation.Mixed => Localizer.Get("Mixed"),
                _ => Localizer.Get("Unknown")
            }}";
        }
    }

    internal void ShowAndFocus()
    {
        this.Show();

        if (AppWindow.Presenter is OverlappedPresenter { State: OverlappedPresenterState.Minimized } presenter)
        {
            presenter.Restore();
        }

        Activate();
        SetForegroundWindow(WindowNative.GetWindowHandle(this));
    }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetForegroundWindow(IntPtr windowHandle);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "LoadImageW")]
    private static extern IntPtr LoadImage(
        IntPtr instance, string name, uint type, int width, int height, uint flags);

    // IMAGE_ICON, with LR_DEFAULTSIZE | LR_LOADFROMFILE: the large size notifications expect.
    private static IntPtr LoadLargeIcon(string path) => LoadImage(IntPtr.Zero, path, 1, 0, 0, 0x0040 | 0x0010);

    private void InitializeTrayIcon()
    {
        _switchMenuItem = CreateMenuItem(SwitchSetupCommand);
        _autoSwitchMenuItem = new ToggleMenuFlyoutItem
        {
            Command = ToggleAutoSwitchCommand
        };

        var contextMenu = new MenuFlyout();
        _openMenuItem = CreateMenuItem(OpenWindowCommand);
        _exitMenuItem = CreateMenuItem(ExitCommand);
        contextMenu.Items.Add(_openMenuItem);
        contextMenu.Items.Add(new MenuFlyoutSeparator());
        contextMenu.Items.Add(_switchMenuItem);
        contextMenu.Items.Add(new MenuFlyoutSeparator());
        contextMenu.Items.Add(_autoSwitchMenuItem);
        contextMenu.Items.Add(new MenuFlyoutSeparator());
        contextMenu.Items.Add(_exitMenuItem);

        _trayIcon = new TaskbarIcon
        {
            ToolTipText = "Monitor Wizard",
            IconSource = new BitmapImage(new Uri("ms-appx:///Assets/AppIcon.ico")),
            ContextFlyout = contextMenu,
            DoubleClickCommand = OpenWindowCommand
        };
        _trayIcon.ForceCreate(enablesEfficiencyMode: false);
        if (!_trayIcon.IsCreated)
        {
            AppServices.Log.Error(Localizer.Get("TrayFailed"));
            return;
        }

        _trayIcon.TrayIcon.MessageWindow.MouseEventReceived += TrayIcon_MouseEventReceived;
    }

    private static MenuFlyoutItem CreateMenuItem(ICommand command)
    {
        var item = new MenuFlyoutItem
        {
            Command = command
        };
        return item;
    }

    private void ExitFromTray()
    {
        _isExiting = true;
        Close();
    }

    private void TitleBar_PaneToggleRequested(TitleBar sender, object args)
    {
        NavView.IsPaneOpen = !NavView.IsPaneOpen;
    }

    private void TitleBar_BackRequested(TitleBar sender, object args)
    {
        NavFrame.GoBack();
    }

    private void NavView_SelectionChanged(NavigationView sender, NavigationViewSelectionChangedEventArgs args)
    {
        if (args.IsSettingsSelected)
        {
            NavFrame.Navigate(typeof(SettingsPage));
        }
        else if (args.SelectedItem is NavigationViewItem item)
        {
            switch (item.Tag)
            {
                case "home":
                    NavFrame.Navigate(typeof(HomePage));
                    break;
                case "displays":
                    NavFrame.Navigate(typeof(DisplaysPage));
                    break;
                case "about":
                    NavFrame.Navigate(typeof(AboutPage));
                    break;
                default:
                    throw new InvalidOperationException($"Unknown navigation item tag: {item.Tag}");
            }
        }
    }
}
