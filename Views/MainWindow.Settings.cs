using System.Windows;
using SearchWin.Models;

namespace SearchWin;

public partial class MainWindow
{
    private bool IsEdgeToEdgeActive =>
        string.Equals(_appSettings.WebViewStyle, "EdgeToEdge", StringComparison.OrdinalIgnoreCase) ||
        (_appSettings.EdgeToEdgeWhenMaximized && WindowState == WindowState.Maximized);

    private Rect GetMainWindowBoundsInDips()
    {
        Point topLeft = RootGrid.PointToScreen(new Point(0, 0));
        var source = PresentationSource.FromVisual(this);
        double scaleX = source?.CompositionTarget?.TransformToDevice.M11 ?? 1.0;
        double scaleY = source?.CompositionTarget?.TransformToDevice.M22 ?? 1.0;

        return new Rect(
            topLeft.X / scaleX,
            topLeft.Y / scaleY,
            RootGrid.ActualWidth,
            RootGrid.ActualHeight);
    }

    private Rect GetWorkspaceBoundsInDips()
    {
        Point topLeft = WorkspaceGrid.PointToScreen(new Point(0, 0));
        var source = PresentationSource.FromVisual(this);
        double scaleX = source?.CompositionTarget?.TransformToDevice.M11 ?? 1.0;
        double scaleY = source?.CompositionTarget?.TransformToDevice.M22 ?? 1.0;

        return new Rect(
            topLeft.X / scaleX,
            topLeft.Y / scaleY,
            Math.Max(460, WorkspaceGrid.ActualWidth),
            Math.Max(400, WorkspaceGrid.ActualHeight));
    }

    private void BtnDownloads_Click(object sender, RoutedEventArgs e)
    {
        if (_downloadsWindow != null)
        {
            _downloadsWindow.Activate();
            return;
        }

        _downloadsWindow = new DownloadsWindow(this, GetMainWindowBoundsInDips(), _downloads.Items);
        _downloadsWindow.Closed += (_, _) => _downloadsWindow = null;
        _downloadsWindow.Show();
    }

    private void BtnSettings_Click(object sender, RoutedEventArgs e) => OpenSettingsWindow();

    private void OpenSettingsWindow()
    {
        if (_settingsWindow != null)
        {
            _settingsWindow.Activate();
            return;
        }

        if (!_isSidebarPinnedOpen && _isSidebarHoverExpanded)
            HideHoverSidebarOverlay(immediate: true);

        string? activeHost = TryExtractHost(_activeTab?.WebView?.Source?.ToString() ?? _activeTab?.Url);
        bool isDark = activeHost != null && _session.ForcedDarkHosts.Contains(activeHost);

        _settingsWindow = new SettingsWindow(
            this,
            GetMainWindowBoundsInDips(),
            _appSettings,
            activeHost,
            isDark,
            updated => ApplySettings(updated, persist: true),
            forceDark => _ = ObserveAsync(ToggleForceDarkForTabAsync(_activeTab, forceDark), "Modo oscuro"));

        _settingsWindow.Closed += (_, _) => _settingsWindow = null;
        _settingsWindow.ShowDialog();
    }

    private void ApplySettings(AppSettings settings, bool persist)
    {
        _appSettings = settings;
        UpdatePerformanceMode();

        // 1. Densidad de pestañas y Pins
        bool spacious = string.Equals(settings.TabDensity, "Spacious", StringComparison.OrdinalIgnoreCase);
        Resources["TabRowMargin"] = spacious ? new Thickness(10, 10, 10, 10) : new Thickness(8, 6, 8, 6);
        Resources["PinTileWidth"] = spacious ? 50.0 : 42.0;
        Resources["PinTileHeight"] = spacious ? 44.0 : 38.0;

        // 2. Iconos de pestañas y Pins (Letras vs Favicons)
        bool useFavicons = string.Equals(settings.TabIconMode, "Favicons", StringComparison.OrdinalIgnoreCase);
        foreach (var space in _session.Spaces)
        {
            foreach (var tab in space.PinnedTabs.Concat(space.Tabs))
            {
                tab.UseFavicon = useFavicons;
                if (!useFavicons) tab.FaviconSource = null;
                else if (tab.FaviconSource == null && tab.WebView?.CoreWebView2 != null)
                    _ = ObserveAsync(_favicons.UpdateAsync(tab), "Icono");
            }
        }

        // 3. Posición de la barra lateral (Izquierda vs Derecha)
        ApplySidebarPosition();

        // 4. Estilo de vista web (Tarjeta redondeada vs Borde a borde)
        ApplyWebViewStyle();

        if (persist)
            ScheduleStateSave();
    }

    private void ApplyWebViewStyle()
    {
        bool edgeToEdge = IsEdgeToEdgeActive;

        if (edgeToEdge)
        {
            WorkspaceGrid.Margin = new Thickness(0);
            WebCardBorder.CornerRadius = new CornerRadius(0);
            WebCardBorder.BorderThickness = new Thickness(0);
            WebViewHostGrid.Margin = new Thickness(0);
            NewTabOverlay.Margin = new Thickness(0);
            NewTabOverlay.CornerRadius = new CornerRadius(0);
            SplitCardBorder.CornerRadius = new CornerRadius(0);
            SplitCardBorder.BorderThickness = new Thickness(0);
        }
        else
        {
            WorkspaceGrid.Margin = IsSidebarOnRight
                ? new Thickness(8, 0, 0, 8)
                : new Thickness(0, 0, 8, 8);
            WebCardBorder.CornerRadius = new CornerRadius(12);
            WebCardBorder.BorderThickness = new Thickness(1);
            WebViewHostGrid.Margin = new Thickness(1);
            NewTabOverlay.Margin = new Thickness(1);
            NewTabOverlay.CornerRadius = new CornerRadius(11);
            SplitCardBorder.CornerRadius = new CornerRadius(12);
            SplitCardBorder.BorderThickness = new Thickness(1);
        }

        RefreshSplitAndPrimaryRoundedRegions();

        if (_settingsWindow != null)
            _settingsWindow.UpdateBounds(GetMainWindowBoundsInDips());
    }
}
