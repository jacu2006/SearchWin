using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
using SearchWin.Models;
using SearchWin.Services;
using static SearchWin.Services.PageScripts;

namespace SearchWin;

public partial class MainWindow
{
    private async Task InitializeTabAsync(BrowserTab tab, BrowserSpace space, WebView2 webView)
    {
        var env = await _profiles.GetEnvironmentForSpaceAsync(space);
        if (_closing || tab.WebView != webView) return;
        await webView.EnsureCoreWebView2Async(env);
        if (_closing || tab.WebView != webView) return;

        WatchFullScreen(webView);
        tab.Activity = new PageActivity(webView.CoreWebView2);
        webView.CoreWebView2.Profile.PreferredColorScheme = CoreWebView2PreferredColorScheme.Dark;
        webView.CoreWebView2.Settings.IsStatusBarEnabled = false;
        webView.CoreWebView2.AddWebResourceRequestedFilter("*", CoreWebView2WebResourceContext.All);
        webView.CoreWebView2.WebResourceRequested += (s, e) => HandleWebResourceRequested(webView, e);
        webView.CoreWebView2.DownloadStarting += (_, e) =>
        {
            _downloads.Start(e, tab.Id);
            BtnDownloads.Visibility = Visibility.Visible;
        };

        webView.CoreWebView2.PermissionRequested += CoreWebView2_PermissionRequested;
        webView.CoreWebView2.NewWindowRequested += async (s, e) =>
        {
            e.Handled = true;
            if (!_closing && tab.WebView == webView)
                await CreateAndActivateTabAsync(space, e.Uri, activate: !_appSettings.OpenLinksInBackground);
        };

        webView.CoreWebView2.DOMContentLoaded += async (s, e) =>
        {
            await ObserveAsync(ApplyPageCustomizationsAsync(tab), "Personalización");
        };

        webView.CoreWebView2.NavigationCompleted += async (_, e) =>
        {
            if (tab.WebView != webView) return;
            if (tab.RestoreScroll is { } saved)
            {
                tab.RestoreScroll = null;
                if (e.IsSuccess && saved.Y > 0 && saved.Url == tab.Url)
                    await ObserveAsync(webView.ExecuteScriptAsync(PageActivity.RestorePosition(saved.Y)), "Restaurar posición");
            }
            if (e.IsSuccess && tab.UseFavicon && tab.WebView == webView && tab.FaviconSource == null)
                await ObserveAsync(_favicons.UpdateAsync(tab), "Icono");
        };

        webView.CoreWebView2.FaviconChanged += async (s, e) =>
        {
            if (tab.UseFavicon && tab.WebView == webView)
                await ObserveAsync(_favicons.UpdateAsync(tab), "Icono");
        };

        webView.CoreWebView2.SourceChanged += (s, e) =>
        {
            string previousUrl = tab.Url;
            string nextUrl = webView.Source?.ToString() ?? tab.Url;
            tab.Url = nextUrl;
            tab.ReadProgress = 0;
            tab.IsReaderMode = false;
            tab.Touch();

            string? prevAuthority = TryExtractAuthority(previousUrl);
            string? nextAuthority = TryExtractAuthority(nextUrl);
            if (!string.Equals(prevAuthority, nextAuthority, StringComparison.OrdinalIgnoreCase))
            {
                tab.FaviconSource = null;

            }

            ScheduleStateSave();
            if (tab == _activeTab)
                SyncChromeWithActiveTab();
            if (tab == _splitTab)
                SplitTitleText.Text = tab.Title;
        };

        webView.CoreWebView2.DocumentTitleChanged += (s, e) =>
        {
            tab.Title = webView.CoreWebView2.DocumentTitle;
            tab.Touch();
            ScheduleStateSave();
            if (tab == _activeTab)
                Title = $"{tab.Title} - SearchWin";
            if (tab == _splitTab)
                SplitTitleText.Text = tab.Title;
            if (tab == _miniPlayerTab)
                MiniPlayerTitle.Text = tab.Title;
        };

        webView.CoreWebView2.IsDocumentPlayingAudioChanged += (s, e) =>
        {
            if (webView.CoreWebView2 == null) return;
            tab.IsPlayingAudio = webView.CoreWebView2.IsDocumentPlayingAudio;
            tab.IsMuted = webView.CoreWebView2.IsMuted;
            if (tab.IsPlayingAudio)
                tab.IsPausedFromMiniPlayer = false;
            UpdateMiniPlayer();
        };

        string key = Guid.NewGuid().ToString("N");
        webView.CoreWebView2.NavigationStarting += (_, _) =>
        {
            tab.SleepDiagnostic = null;
            if (_pickerTab == tab) _pickerTab = null;
        };
        webView.CoreWebView2.WebMessageReceived += (_, e) =>
        {
            if (tab.WebView == webView) HandleWebMessage(tab, space, key, e);
        };
        string script = DocumentHookScript.Replace("__BRIDGE_KEY__", key)
            .Replace("__PICKER__", HideAnythingPickerScript);
        await webView.CoreWebView2.AddScriptToExecuteOnDocumentCreatedAsync(PageActivity.Install + "\n" + script);
    }

    private void AttachWebViewToHost(BrowserTab tab, WebView2 webView)
    {
        var targetHost = tab == _splitTab ? SplitWebViewHostGrid : WebViewHostGrid;
        if (webView.Parent is Panel currentParent && currentParent != targetHost)
        {
            currentParent.Children.Remove(webView);
        }

        if (!targetHost.Children.Contains(webView))
        {
            targetHost.Children.Add(webView);
        }
    }

    private void TabWebView_KeyDown(object sender, KeyEventArgs e) => HandleShortcut(e);

    private void TabWebView_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (sender is WebView2 webView)
            ApplyRoundedRegion(webView);
    }

    private static void CoreWebView2_PermissionRequested(object? sender, CoreWebView2PermissionRequestedEventArgs e)
    {
        if (e.PermissionKind == CoreWebView2PermissionKind.Notifications)
            e.State = CoreWebView2PermissionState.Deny;
    }

    private void HandleWebResourceRequested(WebView2 webView, CoreWebView2WebResourceRequestedEventArgs e)
    {
        if (webView.CoreWebView2 == null) return;

        if (Uri.TryCreate(e.Request.Uri, UriKind.Absolute, out var uri) && _adBlockService.ShouldBlock(uri))
        {
            e.Response = webView.CoreWebView2.Environment.CreateWebResourceResponse(null, 403, "Blocked", "");
        }
    }

    private void HandleWebMessage(BrowserTab tab, BrowserSpace space, string key, CoreWebView2WebMessageReceivedEventArgs e)
    {
        if (space != _activeSpace || (tab != _activeTab && tab != _splitTab) ||
            !Uri.TryCreate(e.Source, UriKind.Absolute, out var source) ||
            source.Scheme is not ("https" or "http") || tab.WebView?.Source != source)
            return;

        try
        {
            string json = e.TryGetWebMessageAsString();
            if (json.Length > 8192) return;
            using var doc = JsonDocument.Parse(json);
            var message = doc.RootElement;
            if (!message.TryGetProperty("type", out var type) || !message.TryGetProperty("value", out var value)) return;
            if (type.GetString() == "scrollProgress")
            {
                if (value.TryGetDouble(out double progress) && progress is >= 0 and <= 1)
                    tab.ReadProgress = progress;
                return;
            }

            if (!message.TryGetProperty("key", out var token) || token.GetString() != key) return;
            if (type.GetString() == "glance" && Uri.TryCreate(value.GetString(), UriKind.Absolute, out var target)
                && target.Scheme is "http" or "https" && target.UserInfo.Length == 0)
            {
                _ = ObserveAsync(OpenGlanceAsync(space, target.AbsoluteUri), "Glance");
            }
            else if (_pickerTab == tab && tab == _activeTab && type.GetString() is "hideElement" or "cancelPicker")
            {
                _pickerTab = null;
                string selector = value.GetString() ?? "";
                if (type.GetString() != "hideElement" || !IsSafeSelector(selector)) return;
                string origin = source.GetLeftPart(UriPartial.Authority);
                if (!_session.HiddenSelectorsByHost.TryGetValue(origin, out var list))
                    _session.HiddenSelectorsByHost[origin] = list = new();
                if (list.Count >= 256 || list.Contains(selector)) return;
                list.Add(selector);
                ScheduleStateSave();
                _ = ObserveAsync(ApplyPageCustomizationsAsync(tab), "Personalización");
            }
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or ArgumentException or System.Runtime.InteropServices.COMException)
        {
            // El documento puede enviar valores de cualquier tipo.
        }
    }

    private async Task OpenGlanceAsync(BrowserSpace space, string url)
    {
        _activeGlanceWindow?.Close();

        bool isolated = space.IsIsolated;
        var env = await _profiles.GetEnvironmentForSpaceAsync(space);
        if (_closing || space != _activeSpace || isolated != space.IsIsolated) return;
        Point topLeft = WebCardBorder.PointToScreen(new Point(0, 0));
        var source = PresentationSource.FromVisual(this);
        double scaleX = source?.CompositionTarget?.TransformToDevice.M11 ?? 1.0;
        double scaleY = source?.CompositionTarget?.TransformToDevice.M22 ?? 1.0;

        var boundsInDips = new Rect(
            topLeft.X / scaleX,
            topLeft.Y / scaleY,
            WebCardBorder.ActualWidth,
            WebCardBorder.ActualHeight);

        _activeGlanceWindow = new GlanceWindow(
            this,
            boundsInDips,
            url,
            env,
            _adBlockService,
            targetUrl => _ = ObserveAsync(CreateAndActivateTabAsync(space, targetUrl), "Abrir pestaña"));

        _activeGlanceWindow.Closed += (_, _) => _activeGlanceWindow = null;
        _activeGlanceWindow.Show();
    }

    private static string? TryExtractAuthority(string? url)
    {
        if (string.IsNullOrWhiteSpace(url)) return null;
        return Uri.TryCreate(url, UriKind.Absolute, out var uri) && !string.IsNullOrWhiteSpace(uri.Authority)
            ? uri.Authority
            : null;
    }
}
