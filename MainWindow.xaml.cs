using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shell;
using System.Windows.Threading;
using Microsoft.Web.WebView2.Wpf;
using SearchWin.Helpers;
using SearchWin.Models;
using SearchWin.Services;

namespace SearchWin;

public partial class MainWindow : Window
{
    private const double CardCornerRadius = 11.0;
    private readonly BrowserSession _session = new();
    private readonly SessionMerger _merger;
    private readonly DownloadService _downloads;
    private readonly FaviconService _favicons = new();
    private readonly WebViewEnvironmentProvider _profiles = new();
    private readonly AdBlockService _adBlockService = new();
    private readonly LocalStateService _localStateService = new();
    private readonly TursoSyncService _tursoSyncService = new();
    private readonly DispatcherTimer _hibernationTimer = new();
    private readonly DispatcherTimer _sidebarHideTimer = new();
    private readonly DispatcherTimer _edgePollTimer = new();
    private readonly DispatcherTimer _saveStateTimer = new();
    private readonly DispatcherTimer _autoSyncTimer = new();
    private readonly DispatcherTimer _ctrlHoldTimer = new();

    private SyncConfig _syncConfig = new();
    private AppSettings _appSettings = new();
    private bool _isRestoringState;
    private bool _isSyncing;
    private bool _closing;
    private BrowserTab? _pickerTab;

    private bool _showShortcutBadges;
    private bool _wasWindowMaximized;

    private BrowserSpace _activeSpace = null!;
    private BrowserTab? _activeTab;
    private BrowserTab? _splitTab;
    private BrowserTab? _miniPlayerTab;
    private GlanceWindow? _activeGlanceWindow;
    private DownloadsWindow? _downloadsWindow;
    private SettingsWindow? _settingsWindow;
    private bool AnimationsDisabled => _appSettings.DisableAnimations || _appSettings.ProfileName == "Eco" || _minimizedAt != null;

    public MainWindow()
    {
        InitializeComponent();
        _downloads = new DownloadService(Dispatcher);
        _merger = new SessionMerger(_session, ReleaseView, InvalidateProfile);
        SpacesList.ItemsSource = _session.Spaces;
        RemoteTabsList.ItemsSource = _session.RemoteDeviceTabs;
        Loaded += MainWindow_Loaded;
        _minimizeTimer.Tick += MinimizeTimer_Tick;

        _sidebarHideTimer.Interval = TimeSpan.FromMilliseconds(180);
        _sidebarHideTimer.Tick += SidebarHideTimer_Tick;

        _edgePollTimer.Interval = TimeSpan.FromMilliseconds(80);
        Activated += (_, _) =>
        {
            if (!_closing && !_isSidebarPinnedOpen && WindowState != WindowState.Minimized)
                _edgePollTimer.Start();
        };
        _edgePollTimer.Tick += EdgePollTimer_Tick;

        _saveStateTimer.Interval = TimeSpan.FromMilliseconds(1000);
        _saveStateTimer.Tick += async (_, _) =>
        {
            _saveStateTimer.Stop();
            await ObserveAsync(SaveLocalStateAsync(), "Guardar sesión");
        };

        _autoSyncTimer.Interval = TimeSpan.FromSeconds(60);
        _autoSyncTimer.Tick += async (_, _) =>
        {
            if (_syncConfig.Enabled && !_isSyncing)
                await RunTursoSyncAsync();
        };

        _ctrlHoldTimer.Interval = TimeSpan.FromMilliseconds(250);
        _ctrlHoldTimer.Tick += (_, _) =>
        {
            _ctrlHoldTimer.Stop();
            if ((Keyboard.Modifiers & ModifierKeys.Control) == ModifierKeys.Control &&
                (Keyboard.Modifiers & (ModifierKeys.Shift | ModifierKeys.Alt)) == 0)
            {
                ShowNumericShortcutBadges();
            }
        };
    }

    private async void MainWindow_Loaded(object sender, RoutedEventArgs e)
    {
        // Hook para que WindowStyle="None" + WindowChrome respete la barra de tareas al maximizar
        NativeWindowHelper.AttachWorkAreaMaximizeHook(this);

        // Activa Mica en Windows 11; si falla (Windows 10), mantiene fondo oscuro sólido
        if (!NativeWindowHelper.TryEnableWindows11Mica(this, darkCaption: true))
        {
            Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#141417"));
        }

        _localStateService.Warning += message =>
        {
            void ShowWarning() => MessageBox.Show(this, message, "SearchWin", MessageBoxButton.OK, MessageBoxImage.Warning);
            if (Dispatcher.CheckAccess()) ShowWarning();
            else Dispatcher.BeginInvoke(ShowWarning);
        };
        _syncConfig = _localStateService.LoadSyncConfig();
        UpdateSyncStatusBadge();

        // Restaura estado local offline (con carga diferida de WebView2)
        var savedState = _localStateService.LoadAppState();
        BrowserSpace initialSpace;

        if (savedState?.IsWindowMaximized == true)
        {
            _wasWindowMaximized = true;
            WindowState = WindowState.Maximized;
        }

        if (savedState != null && savedState.Spaces.Count > 0)
        {
            _isRestoringState = true;
            try
            {
                _adBlockService.IsEnabled = savedState.AdBlockEnabled;
                UpdateAdBlockButtonVisual();

                _appSettings = savedState.Settings ?? new AppSettings();
                initialSpace = _session.Restore(savedState, _appSettings);
            }
            finally
            {
                _isRestoringState = false;
            }
        }
        else
        {
            initialSpace = _session.CreateDefaultSpaces();
        }

        // Temporizador de hibernación automática cada 30 segundos
        UpdatePerformanceMode();
        _hibernationTimer.Interval = TimeSpan.FromSeconds(15);
        _hibernationTimer.Tick += HibernationTimer_Tick;
        _hibernationTimer.Start();

        if (_syncConfig.LastSyncUtc > 0 || _syncConfig.DatabaseUrl.Length > 0)
            foreach (var space in _session.Spaces)
                foreach (var tab in space.PinnedTabs.Concat(space.Tabs))
                    _session.KnownSyncTabs.Add(tab.Id);

        ApplySettings(_appSettings, persist: false);

        // Si el usuario eligió "Abrir la página Nueva pestaña" al iniciar, crea la Nueva Pestaña
        // ANTES de SwitchSpaceAsync para no despertar ningún Pin (todos los Pins quedan hibernados/cerrados).
        if (string.Equals(_appSettings.StartupBehavior, "NewTab", StringComparison.OrdinalIgnoreCase))
        {
            initialSpace.LastActiveTab = BrowserSession.AddTab(initialSpace, _appSettings);
        }

        await SwitchSpaceAsync(initialSpace);
        if (_closing) return;

        _autoSyncTimer.Start();
        if (_syncConfig.Enabled)
        {
            _ = RunTursoSyncAsync();
        }
    }

    private static void ReportFailure(string operation, Exception error)
    {
        System.Diagnostics.Trace.TraceError("{0}: {1} (0x{2:X8})", operation, error.GetType().Name, error.HResult);
    }

    private static async Task ObserveAsync(Task operation, string name)
    {
        try { await operation; }
        catch (Exception error) { ReportFailure(name, error); }
    }

    private void ScheduleStateSave()
    {
        if (_isRestoringState) return;
        _saveStateTimer.Stop();
        _saveStateTimer.Start();
    }

    private LocalAppState BuildLocalAppState() =>
        _session.Capture(_activeSpace?.Id, _adBlockService.IsEnabled, _wasWindowMaximized, _appSettings);

    private Task<bool> SaveLocalStateAsync()
    {
        if (_isRestoringState || _session.Spaces.Count == 0) return Task.FromResult(true);
        return _localStateService.SaveAppStateAsync(BuildLocalAppState());
    }

    // Controles de ventana (disparan animaciones nativas DWM de Windows 11)
    private void BtnMinimize_Click(object sender, RoutedEventArgs e) => NativeWindowHelper.MinimizeWindow(this);

    private void BtnMaximize_Click(object sender, RoutedEventArgs e) => NativeWindowHelper.ToggleMaximizeWindow(this);

    private void BtnClose_Click(object sender, RoutedEventArgs e) => Close();

    private void Window_StateChanged(object? sender, EventArgs e)
    {
        HandleWindowVisibility();
        if (_fullView != null) return;
        bool isMaximized = WindowState == WindowState.Maximized;
        if (WindowState == WindowState.Maximized || WindowState == WindowState.Normal)
        {
            _wasWindowMaximized = isMaximized;
            ScheduleStateSave();
        }

        BtnMaximize.Content = isMaximized ? "\uE923" : "\uE922";
        BtnMaximize.ToolTip = isMaximized ? "Restaurar" : "Maximizar";

        var chrome = WindowChrome.GetWindowChrome(this);
        if (chrome != null)
            chrome.ResizeBorderThickness = isMaximized ? new Thickness(0) : new Thickness(6);

        if (WindowState == WindowState.Minimized)
            _edgePollTimer.Stop();
        else if (!_isSidebarPinnedOpen && IsActive && !_edgePollTimer.IsEnabled)
            _edgePollTimer.Start();

        ApplyWebViewStyle();
    }

    private void Window_Closing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        _closing = true;
        LeaveFullScreen();
        _taskManager?.Close();
        _favicons.Stop();
        _minimizeTimer.Stop();
        _hibernationTimer.Stop();
        _sidebarHideTimer.Stop();
        _edgePollTimer.Stop();
        _saveStateTimer.Stop();
        _autoSyncTimer.Stop();
        _ctrlHoldTimer.Stop();

        if (!SaveLocalStateAsync().GetAwaiter().GetResult())
            MessageBox.Show(this, "No se pudo guardar la última sesión.", "SearchWin", MessageBoxButton.OK, MessageBoxImage.Warning);
        _tursoSyncService.Dispose();

        _downloadsWindow?.Close();
        _settingsWindow?.Close();

        if (_sidebarOverlayWindow != null)
        {
            EnsureSidebarParentedTo(SidebarContainer);
            _sidebarOverlayWindow.Close();
            _sidebarOverlayWindow = null;
        }
        _activeGlanceWindow?.Close();

        if (_aiWebView != null)
        {
            _aiWebView.SizeChanged -= AiWebView_SizeChanged;
            _aiWebView.KeyDown -= TabWebView_KeyDown;
            AiWebViewHostGrid.Children.Remove(_aiWebView);
            _aiWebView.Dispose();
            _aiWebView = null;
        }

        foreach (var space in _session.Spaces)
        {
            foreach (var tab in space.PinnedTabs.Concat(space.Tabs))
            {
                if (tab.WebView != null)
                {
                    tab.WebView.KeyDown -= TabWebView_KeyDown;
                    tab.WebView.KeyUp -= Window_PreviewKeyUp;
                    tab.WebView.SizeChanged -= TabWebView_SizeChanged;
                    if (tab.WebView.Parent is Panel parent)
                        parent.Children.Remove(tab.WebView);
                    tab.WebView.Dispose();
                    tab.WebView = null;
                }
            }
        }
    }
}
