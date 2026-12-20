using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Web.WebView2.Wpf;
using SearchWin.Models;
using SearchWin.Services;

namespace SearchWin;

public partial class MainWindow
{
    private static readonly TimeSpan AutoSleepThreshold = TimeSpan.FromMinutes(5);

    private async Task SwitchSpaceAsync(BrowserSpace targetSpace)
    {
        if (_activeSpace != null)
            _activeSpace.IsActive = false;

        if (_splitTab != null)
            CloseSplitView(animate: false);

        _activeSpace = targetSpace;
        _activeSpace.IsActive = true;

        SpaceHeaderText.Text = targetSpace.Name;
        SpaceIsolationText.Text = $"· {targetSpace.IsolationLabel}";
        PinnedTabsList.ItemsSource = targetSpace.PinnedTabs;
        TabsList.ItemsSource = targetSpace.Tabs;

        var tabToFocus = targetSpace.LastActiveTab
                         ?? targetSpace.Tabs.FirstOrDefault()
                         ?? targetSpace.PinnedTabs.FirstOrDefault();

        if (tabToFocus == null)
        {
            await CreateAndActivateTabAsync(targetSpace);
        }
        else
        {
            await ActivateTabAsync(tabToFocus);
        }

        ScheduleStateSave();
    }

    private async Task<BrowserTab> CreateAndActivateTabAsync(
        BrowserSpace space, string? initialUrl = null, bool isPinned = false, bool activate = true)
    {
        var tab = BrowserSession.AddTab(space, _appSettings, initialUrl, isPinned);
        if (activate && space == _activeSpace)
            await ActivateTabAsync(tab);
        else if (!tab.IsNewTabPage)
        {
            await EnsureWebViewAndNavigateAsync(tab, space, tab.Url);
        }

        ScheduleStateSave();
        return tab;
    }

    private async Task EnsureWebViewAndNavigateAsync(BrowserTab tab, BrowserSpace space, string targetUrl)
    {
        if (_closing) return;
        long version = ++tab.NavigationVersion;
        try
        {
            string cleanUrl = AdBlockService.StripTrackingParameters(targetUrl);
            tab.Url = cleanUrl;
            if (tab.WebView == null)
            {
                var webView = new WebView2
                {
                    // Lienzo blanco estándar web (igual que Brave/Chrome) para no romper sitios claros sin background explícito
                    DefaultBackgroundColor = System.Drawing.Color.White,
                    Visibility = (tab == _activeTab || tab == _splitTab) ? Visibility.Visible : Visibility.Collapsed
                };

                tab.WebView = webView;
                AttachWebViewToHost(tab, webView);

                webView.KeyDown += TabWebView_KeyDown;
                webView.KeyUp += Window_PreviewKeyUp;
                webView.SizeChanged += TabWebView_SizeChanged;
                tab.Initialization = InitializeTabAsync(tab, space, webView);
            }

            var view = tab.WebView;
            if (tab.Initialization != null)
                await tab.Initialization;
            if (_closing || tab.WebView != view || version != tab.NavigationVersion) return;

            tab.ReadProgress = 0;
            tab.IsReaderMode = false;
            view.CoreWebView2.Navigate(cleanUrl);
            ApplyRoundedRegion(view);
        }
        catch (Exception ex)
        {
            if (_closing || version != tab.NavigationVersion) return;
            ReportFailure("Navegación", ex);
            ReleaseView(tab);
            tab.Title = "Error de navegación · Vuelve a abrir la pestaña";
            if (tab == _activeTab) SyncChromeWithActiveTab();
        }
    }

    private async Task NavigateActiveTabAsync(string rawInput)
    {
        if (_activeTab == null) return;

        string input = rawInput.Trim();
        if (string.IsNullOrEmpty(input)) return;

        string targetUrl = NavigationService.Resolve(input, _appSettings.SearchEngine);
        var tab = _activeTab;
        var ownerSpace = _session.Spaces.FirstOrDefault(s => s.Id == tab.SpaceId) ?? _activeSpace;

        if (tab.IsNewTabPage)
        {
            tab.IsNewTabPage = false;
            tab.Title = "Cargando...";
            NewTabOverlay.Visibility = Visibility.Collapsed;
        }

        await EnsureWebViewAndNavigateAsync(tab, ownerSpace, targetUrl);

        if (_closing) return;
        if (tab == _activeTab && tab.WebView != null)
        {
            tab.WebView.Visibility = Visibility.Visible;
            ApplyRoundedRegion(tab.WebView);
            if (!_isSidebarPinnedOpen && _isSidebarHoverExpanded)
            {
                HideHoverSidebarOverlay();
                Activate();
            }
            tab.WebView.Focus();
            SyncChromeWithActiveTab();
        }
        else
        {
            CollapseHoverSidebarIfNeeded();
        }
    }

    private async Task ActivateTabAsync(BrowserTab tab)
    {
        if (_closing || tab.SpaceId != _activeSpace.Id ||
            (!_activeSpace.PinnedTabs.Contains(tab) && !_activeSpace.Tabs.Contains(tab))) return;
        if (_splitTab == tab)
        {
            SwapSplitViewPanes();
            return;
        }

        if (_activeTab != null && _activeTab != tab)
        {
            _pickerTab = null;
            _activeTab.IsActive = false;
            _activeTab.LastActiveUtc = DateTime.UtcNow;
            if (_activeTab.WebView != null && _activeTab != _splitTab)
                _activeTab.WebView.Visibility = Visibility.Collapsed;
        }

        _activeTab = tab;
        _activeTab.IsActive = true;
        _activeTab.LastActiveUtc = DateTime.UtcNow;
        _activeSpace.LastActiveTab = tab;

        if (tab.IsNewTabPage)
        {
            if (tab.WebView != null)
                tab.WebView.Visibility = Visibility.Collapsed;

            NewTabOverlay.Visibility = Visibility.Visible;
            NewTabSearchBox.Text = string.Empty;
            NewTabPlaceholder.Visibility = Visibility.Visible;

            _ = Dispatcher.BeginInvoke(DispatcherPriority.Input, () =>
            {
                if (_activeTab == tab && tab.IsNewTabPage)
                {
                    NewTabSearchBox.Focus();
                }
            });
        }
        else
        {
            NewTabOverlay.Visibility = Visibility.Collapsed;

            // Carga diferida: si la pestaña se restauró desde state.json sin WebView2, lo crea al hacer clic
            if (tab.WebView == null && !string.IsNullOrWhiteSpace(tab.Url))
            {
                tab.IsSuspended = false;
                var ownerSpace = _session.Spaces.FirstOrDefault(s => s.Id == tab.SpaceId) ?? _activeSpace;
                await EnsureWebViewAndNavigateAsync(tab, ownerSpace, tab.Url);
            }

            if (tab != _activeTab) return;
            if (tab.WebView != null)
            {
                AttachWebViewToHost(tab, tab.WebView);
                tab.WebView.Visibility = Visibility.Visible;

                if (tab.IsSuspended && tab.WebView.CoreWebView2 != null)
                {
                    if (tab.WebView.CoreWebView2.IsSuspended)
                        tab.WebView.CoreWebView2.Resume();

                    tab.IsSuspended = false;
                }

                ApplyRoundedRegion(tab.WebView);
            }
        }

        SyncChromeWithActiveTab();
        UpdateMiniPlayer();
        ScheduleStateSave();
    }

    private void SyncChromeWithActiveTab()
    {
        if (_activeTab == null) return;

        if (!UrlBox.IsKeyboardFocused)
            UrlBox.Text = _activeTab.IsNewTabPage ? string.Empty : _activeTab.Url;

        Title = $"{_activeTab.Title} - SearchWin";
        BtnBack.IsEnabled = !_activeTab.IsNewTabPage && (_activeTab.WebView?.CanGoBack ?? false);
        BtnForward.IsEnabled = !_activeTab.IsNewTabPage && (_activeTab.WebView?.CanGoForward ?? false);
        UpdateReaderModeButtonVisual();
    }

    private void UpdateReaderModeButtonVisual()
    {
        bool canUseReader = _activeTab is { IsNewTabPage: false, WebView.CoreWebView2: not null };
        bool isActive = canUseReader && _activeTab!.IsReaderMode;

        BtnReaderMode.IsEnabled = canUseReader;
        BtnReaderMode.Background = isActive
            ? new SolidColorBrush((Color)ColorConverter.ConvertFromString("#2D2D38"))
            : Brushes.Transparent;
        BtnReaderMode.Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString(
            isActive ? "#FAFAFA" : "#A1A1AA"));
    }

    private async Task CloseOrSleepTabAsync(BrowserTab tab, bool forceClose = false)
    {
        if (tab.IsPinned && !forceClose)
        {
            await SleepTabAsync(tab);
            return;
        }

        if (_splitTab == tab)
        {
            CloseSplitView(animate: false);
        }

        _session.RecordClose(tab);

        var ownerSpace = _session.Spaces.FirstOrDefault(s => s.Id == tab.SpaceId) ?? _activeSpace;
        bool wasActive = tab == _activeTab;

        ownerSpace.PinnedTabs.Remove(tab);
        ownerSpace.Tabs.Remove(tab);
        BrowserSession.ReindexSortOrders(ownerSpace);
        ScheduleStateSave();

        ReleaseView(tab);
        UpdateMiniPlayer();

        if (wasActive)
        {
            _activeTab = null;
            var nextTab = ownerSpace.Tabs.LastOrDefault(t => t != _splitTab)
                          ?? ownerSpace.PinnedTabs.LastOrDefault(t => t != _splitTab);
            if (nextTab != null)
                await ActivateTabAsync(nextTab);
            else
                await CreateAndActivateTabAsync(ownerSpace);
        }
    }

    private void ReleaseView(BrowserTab tab)
    {
        tab.NavigationVersion++;
        tab.Initialization = null;
        if (_pickerTab == tab) _pickerTab = null;
        if (tab == _splitTab) CloseSplitView(animate: false);
        if (tab.WebView != null)
        {
            tab.WebView.KeyDown -= TabWebView_KeyDown;
            tab.WebView.KeyUp -= Window_PreviewKeyUp;
            tab.WebView.SizeChanged -= TabWebView_SizeChanged;
            if (tab.WebView.Parent is Panel parent)
                parent.Children.Remove(tab.WebView);
            var view = tab.WebView;
            tab.WebView = null;
            view.Dispose();
        }

        if (_miniPlayerTab == tab)
            _miniPlayerTab = null;

        tab.IsPlayingAudio = false;
        tab.IsPausedFromMiniPlayer = false;
        tab.IsSuspended = !tab.IsNewTabPage;
    }

    private async Task ReopenLastClosedTabAsync()
    {
        var entry = _session.PopClosedTab();
        if (entry == null) return;
        var targetSpace = _session.Spaces.FirstOrDefault(s => s.Id == entry.SpaceId) ?? _activeSpace;

        if (targetSpace != _activeSpace)
            await SwitchSpaceAsync(targetSpace);

        await CreateAndActivateTabAsync(targetSpace, entry.Url, entry.IsPinned);
    }

    private async Task CycleActiveTabAsync(bool reverse)
    {
        var orderedTabs = _activeSpace.PinnedTabs.Concat(_activeSpace.Tabs).ToList();
        if (orderedTabs.Count <= 1) return;

        int currentIndex = _activeTab != null ? orderedTabs.IndexOf(_activeTab) : -1;
        int nextIndex = currentIndex < 0
            ? 0
            : (reverse
                ? (currentIndex - 1 + orderedTabs.Count) % orderedTabs.Count
                : (currentIndex + 1) % orderedTabs.Count);

        await ActivateTabAsync(orderedTabs[nextIndex]);
    }

    private async void HibernationTimer_Tick(object? sender, EventArgs e)
    {
        _hibernationTimer.Stop();
        try { await ObserveAsync(HibernateInactiveTabsAsync(), "Hibernación automática"); }
        finally
        {
            if (!_closing) _hibernationTimer.Start();
        }
    }

    private async Task HibernateInactiveTabsAsync()
    {
        var now = DateTime.UtcNow;

        foreach (var space in _session.Spaces.ToList())
        {
            var allTabs = space.PinnedTabs.Concat(space.Tabs).ToList();
            foreach (var tab in allTabs)
            {
                if (tab.IsActive || tab == _splitTab || tab.IsSuspended || tab.IsNewTabPage || tab.WebView?.CoreWebView2 == null)
                    continue;

                if (tab.WebView.CoreWebView2.IsDocumentPlayingAudio)
                    continue;

                if (now - tab.LastActiveUtc >= AutoSleepThreshold)
                {
                    await SleepTabAsync(tab);
                }
            }
        }
    }

    private async Task SleepTabAsync(BrowserTab tab)
    {
        var view = tab.WebView;
        if (_closing || view?.CoreWebView2 == null || tab.IsSuspended || tab.Initialization is { IsCompleted: false })
            return;

        if (tab == _splitTab)
            CloseSplitView(animate: false);

        if (tab == _activeTab)
        {
            var fallback = _activeSpace.Tabs.FirstOrDefault(t => t != tab && t != _splitTab)
                           ?? _activeSpace.PinnedTabs.FirstOrDefault(t => t != tab && t != _splitTab);

            if (fallback != null)
            {
                await ActivateTabAsync(fallback);
            }
            else
            {
                await CreateAndActivateTabAsync(_activeSpace);
            }
        }
        else
        {
            view.Visibility = Visibility.Collapsed;
        }

        await Task.Delay(150);
        if (_closing || tab.WebView != view || tab == _activeTab || tab == _splitTab ||
            view.Visibility == Visibility.Visible) return;

        try
        {
            var core = view.CoreWebView2;
            if (!await core.TrySuspendAsync() || _closing || tab.WebView != view) return;
            if (tab == _activeTab || tab == _splitTab || view.Visibility == Visibility.Visible)
                core.Resume();
            else
                tab.IsSuspended = true;
        }
        catch (Exception ex)
        {
            if (!_closing && tab.WebView == view) ReportFailure("Suspender pestaña", ex);
        }
    }
}
