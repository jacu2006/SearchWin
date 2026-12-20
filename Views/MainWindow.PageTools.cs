using System.Text.Json;
using System.Windows;
using System.Windows.Media;
using SearchWin.Models;
using SearchWin.Services;
using static SearchWin.Services.PageScripts;

namespace SearchWin;

public partial class MainWindow
{
    private async Task ToggleReaderModeAsync()
    {
        if (_activeTab is not { IsNewTabPage: false, WebView.CoreWebView2: not null })
            return;

        var tab = _activeTab;
        var view = tab.WebView;
        var source = view.Source;
        bool IsCurrentDocument() => !_closing && tab.WebView == view && source == view.Source;

        if (!tab.IsReaderMode)
        {
            await view.CoreWebView2.ExecuteScriptAsync(ReaderModeScript);
            if (!IsCurrentDocument()) return;
            if (AnimationsDisabled)
            {
                await view.CoreWebView2.ExecuteScriptAsync(
                    "const r = document.getElementById('__searchwin-reader-root'); if (r) { r.style.animation = 'none'; r.style.opacity = '1'; }");
                if (!IsCurrentDocument()) return;
            }
            tab.IsReaderMode = true;
        }
        else
        {
            if (!AnimationsDisabled)
            {
                await view.CoreWebView2.ExecuteScriptAsync("document.body.style.opacity = '0';");
                await Task.Delay(150);
                if (!IsCurrentDocument()) return;
            }
            tab.IsReaderMode = false;
            view.Reload();
        }
        if (tab == _activeTab) UpdateReaderModeButtonVisual();
    }

    private async void BtnReaderMode_Click(object sender, RoutedEventArgs e) => await ObserveAsync(ToggleReaderModeAsync(), "Modo lectura");

    private void BtnAdBlockToggle_Click(object sender, RoutedEventArgs e)
    {
        _adBlockService.IsEnabled = !_adBlockService.IsEnabled;
        UpdateAdBlockButtonVisual();
        ScheduleStateSave();

        // Recarga automáticamente para aplicar los cambios de bloqueo inmediatamente
        if (_activeTab is { IsNewTabPage: false, WebView: not null })
            _activeTab.WebView.Reload();

        if (_splitTab is { IsNewTabPage: false, WebView: not null })
            _splitTab.WebView.Reload();
    }

    private void UpdateAdBlockButtonVisual()
    {
        BtnAdBlockToggle.Content = _adBlockService.IsEnabled ? "AdBlock: ON" : "AdBlock: OFF";
        BtnAdBlockToggle.Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString(
            _adBlockService.IsEnabled ? "#34D399" : "#C4C4CE"));
    }

    private void BtnToggleAudioMute_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if ((sender as FrameworkElement)?.DataContext is not BrowserTab tab) return;
        if (tab.WebView?.CoreWebView2 == null) return;

        bool nextMuted = !tab.WebView.CoreWebView2.IsMuted;
        tab.WebView.CoreWebView2.IsMuted = nextMuted;
        tab.IsMuted = nextMuted;
    }

    private static string? TryExtractHost(string? url)
    {
        if (string.IsNullOrWhiteSpace(url)) return null;
        return Uri.TryCreate(url, UriKind.Absolute, out var uri) && !string.IsNullOrWhiteSpace(uri.Host)
            ? uri.Host
            : null;
    }

    private async Task ApplyPageCustomizationsAsync(BrowserTab tab)
    {
        if (tab.WebView?.CoreWebView2 == null) return;
        string? host = TryExtractHost(tab.WebView.Source?.ToString() ?? tab.Url);
        if (string.IsNullOrWhiteSpace(host)) return;

        // Las reglas se limitan al origen, incluido el esquema y el puerto.
        string? origin = tab.WebView.Source?.GetLeftPart(UriPartial.Authority);
        if (origin != null && _session.HiddenSelectorsByHost.TryGetValue(origin, out var selectors) && selectors.Count > 0)
        {
            string css = string.Join(", ", selectors) + " { display: none !important; }";
            string cssJson = JsonSerializer.Serialize(css);
            await tab.WebView.CoreWebView2.ExecuteScriptAsync($$"""
                (() => {
                    if (location.origin !== {{JsonSerializer.Serialize(origin)}}) return;
                    let s = document.getElementById('sw-hide-anything');
                    if (!s) {
                        s = document.createElement('style');
                        s.id = 'sw-hide-anything';
                        (document.head || document.documentElement).appendChild(s);
                    }
                    s.textContent = {{cssJson}};
                })();
                """);
        }

        // 2. Darken Pages: inyectar modo oscuro forzado si el host está activo
        if (_session.ForcedDarkHosts.Contains(host))
        {
            await ApplyDarkenStyleToTabAsync(tab, enable: true);
        }
    }

    private async Task StartHideAnythingPickerAsync()
    {
        if (_activeTab is not { IsNewTabPage: false, WebView.CoreWebView2: not null })
            return;

        var view = _activeTab.WebView;
        _pickerTab = _pickerTab == _activeTab ? null : _activeTab;
        await view.CoreWebView2.ExecuteScriptAsync("window.__swStartPicker?.()");
        if (_activeTab?.WebView == view) view.Focus();
    }

    private async void MenuRestoreHiddenElements_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not BrowserTab tab) return;
        string? host = TryExtractHost(tab.WebView?.Source?.ToString() ?? tab.Url);
        if (string.IsNullOrWhiteSpace(host)) return;

        if (Uri.TryCreate(tab.WebView?.Source?.ToString() ?? tab.Url, UriKind.Absolute, out var page)
            && _session.HiddenSelectorsByHost.Remove(page.GetLeftPart(UriPartial.Authority)))
        {
            ScheduleStateSave();
        }

        if (tab.WebView?.CoreWebView2 != null)
        {
            await tab.WebView.CoreWebView2.ExecuteScriptAsync(
                "document.getElementById('sw-hide-anything')?.remove();");
        }
    }

    private async Task ApplyDarkenStyleToTabAsync(BrowserTab tab, bool enable)
    {
        if (tab.WebView?.CoreWebView2 == null) return;

        if (enable)
        {
            string cssJson = JsonSerializer.Serialize(DarkenPageCss);
            await tab.WebView.CoreWebView2.ExecuteScriptAsync($$"""
                (() => {
                    let s = document.getElementById('sw-darken-page');
                    if (!s) {
                        s = document.createElement('style');
                        s.id = 'sw-darken-page';
                        (document.head || document.documentElement).appendChild(s);
                    }
                    s.textContent = {{cssJson}};
                })();
                """);
        }
        else
        {
            await tab.WebView.CoreWebView2.ExecuteScriptAsync(
                "document.getElementById('sw-darken-page')?.remove();");
        }
    }

    private async Task ToggleForceDarkForTabAsync(BrowserTab? tab, bool? explicitState = null)
    {
        if (tab == null) return;
        string? host = TryExtractHost(tab.WebView?.Source?.ToString() ?? tab.Url);
        if (string.IsNullOrWhiteSpace(host)) return;

        bool enable = explicitState ?? !_session.ForcedDarkHosts.Contains(host);
        if (enable)
            _session.ForcedDarkHosts.Add(host);
        else
            _session.ForcedDarkHosts.Remove(host);

        ScheduleStateSave();

        // Aplica inmediatamente en todas las pestañas abiertas de ese dominio
        foreach (var space in _session.Spaces)
        {
            foreach (var t in space.PinnedTabs.Concat(space.Tabs))
            {
                if (t.WebView?.CoreWebView2 != null &&
                    string.Equals(TryExtractHost(t.WebView.Source?.ToString() ?? t.Url), host, StringComparison.OrdinalIgnoreCase))
                {
                    await ApplyDarkenStyleToTabAsync(t, enable);
                }
            }
        }
    }

    private async void MenuToggleForceDark_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is BrowserTab tab)
            await ToggleForceDarkForTabAsync(tab);
    }
}
