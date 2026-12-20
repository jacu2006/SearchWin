using System.Windows;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using SearchWin.Models;

namespace SearchWin;

public partial class MainWindow
{
    private static readonly Duration SplitAnimationDuration = new(TimeSpan.FromMilliseconds(220));

    private async Task OpenInSplitViewAsync(BrowserTab targetTab)
    {
        if (targetTab == _activeTab)
        {
            var other = _activeSpace.Tabs.FirstOrDefault(t => t != targetTab)
                        ?? _activeSpace.PinnedTabs.FirstOrDefault(t => t != targetTab);
            if (other == null) return;
            targetTab = other;
        }

        if (_splitTab != null && _splitTab != targetTab)
        {
            ReturnTabToPrimaryHost(_splitTab);
        }

        _splitTab = targetTab;
        SplitTitleText.Text = targetTab.Title;

        if (targetTab.IsNewTabPage)
        {
            var ownerSpace = _session.Spaces.FirstOrDefault(s => s.Id == targetTab.SpaceId) ?? _activeSpace;
            targetTab.IsNewTabPage = false;
            await EnsureWebViewAndNavigateAsync(targetTab, ownerSpace, "https://duckduckgo.com");
        }
        else if (targetTab.WebView == null && !string.IsNullOrWhiteSpace(targetTab.Url))
        {
            var ownerSpace = _session.Spaces.FirstOrDefault(s => s.Id == targetTab.SpaceId) ?? _activeSpace;
            targetTab.IsSuspended = false;
            await EnsureWebViewAndNavigateAsync(targetTab, ownerSpace, targetTab.Url);
        }

        if (_closing || _splitTab != targetTab) return;
        if (targetTab.WebView != null)
        {
            AttachWebViewToHost(targetTab, targetTab.WebView);
            // Oculta brevemente el HWND durante la animación de apertura para evitar parpadeos Airspace
            targetTab.WebView.Visibility = Visibility.Collapsed;

            if (targetTab.IsSuspended && targetTab.WebView.CoreWebView2 != null)
            {
                if (targetTab.WebView.CoreWebView2.IsSuspended)
                    targetTab.WebView.CoreWebView2.Resume();
                targetTab.IsSuspended = false;
            }
        }

        if (AnimationsDisabled)
        {
            PrimaryPaneColumn.Width = new GridLength(1, GridUnitType.Star);
            SplitSplitterColumn.Width = new GridLength(6);
            SplitPaneColumn.Width = new GridLength(1, GridUnitType.Star);
            SplitCardBorder.BeginAnimation(WidthProperty, null);
            SplitCardBorder.BeginAnimation(OpacityProperty, null);
            SplitCardBorder.Width = double.NaN;
            SplitCardBorder.Opacity = 1;
            SplitCardBorder.Visibility = Visibility.Visible;
            SplitGridSplitter.Visibility = Visibility.Visible;
            if (_splitTab?.WebView != null)
                _splitTab.WebView.Visibility = Visibility.Visible;
            RefreshSplitAndPrimaryRoundedRegions();
            return;
        }

        double targetWidth = Math.Max(260, (WorkspaceGrid.ActualWidth - 6) / 2.0);

        PrimaryPaneColumn.Width = new GridLength(1, GridUnitType.Star);
        SplitSplitterColumn.Width = new GridLength(6);
        SplitPaneColumn.Width = GridLength.Auto;

        SplitCardBorder.BeginAnimation(WidthProperty, null);
        SplitCardBorder.BeginAnimation(OpacityProperty, null);
        SplitCardBorder.Width = 0;
        SplitCardBorder.Opacity = 0;
        SplitCardBorder.Visibility = Visibility.Visible;
        SplitGridSplitter.Visibility = Visibility.Visible;

        var easing = new CubicEase { EasingMode = EasingMode.EaseOut };
        var widthAnim = new DoubleAnimation
        {
            From = 0,
            To = targetWidth,
            Duration = SplitAnimationDuration,
            EasingFunction = easing
        };

        widthAnim.Completed += (_, _) =>
        {
            SplitCardBorder.BeginAnimation(WidthProperty, null);
            SplitCardBorder.Width = double.NaN;
            SplitPaneColumn.Width = new GridLength(1, GridUnitType.Star);

            if (_splitTab?.WebView != null)
                _splitTab.WebView.Visibility = Visibility.Visible;

            RefreshSplitAndPrimaryRoundedRegions();
        };

        var opacityAnim = new DoubleAnimation
        {
            From = 0,
            To = 1,
            Duration = SplitAnimationDuration,
            EasingFunction = easing
        };

        SplitCardBorder.BeginAnimation(WidthProperty, widthAnim);
        SplitCardBorder.BeginAnimation(OpacityProperty, opacityAnim);
    }

    private void ReturnTabToPrimaryHost(BrowserTab tab)
    {
        if (tab.WebView == null) return;

        SplitWebViewHostGrid.Children.Remove(tab.WebView);
        if (!WebViewHostGrid.Children.Contains(tab.WebView))
            WebViewHostGrid.Children.Add(tab.WebView);

        tab.WebView.Visibility = tab == _activeTab ? Visibility.Visible : Visibility.Collapsed;
    }

    private void CloseSplitView(bool animate = true)
    {
        var tabToReturn = _splitTab;
        _splitTab = null;

        if (!animate || AnimationsDisabled || SplitCardBorder.Visibility != Visibility.Visible)
        {
            if (tabToReturn != null)
                ReturnTabToPrimaryHost(tabToReturn);

            SplitCardBorder.BeginAnimation(WidthProperty, null);
            SplitCardBorder.BeginAnimation(OpacityProperty, null);
            SplitCardBorder.Width = double.NaN;
            SplitCardBorder.Opacity = 1;
            SplitGridSplitter.Visibility = Visibility.Collapsed;
            SplitCardBorder.Visibility = Visibility.Collapsed;
            SplitSplitterColumn.Width = new GridLength(0);
            SplitPaneColumn.Width = new GridLength(0);
            PrimaryPaneColumn.Width = new GridLength(1, GridUnitType.Star);
            RefreshSplitAndPrimaryRoundedRegions();
            return;
        }

        if (tabToReturn?.WebView != null)
            tabToReturn.WebView.Visibility = Visibility.Collapsed;

        double startWidth = SplitCardBorder.ActualWidth > 0 ? SplitCardBorder.ActualWidth : 300;
        SplitPaneColumn.Width = GridLength.Auto;
        SplitCardBorder.Width = startWidth;
        SplitGridSplitter.Visibility = Visibility.Collapsed;
        SplitSplitterColumn.Width = new GridLength(0);

        var easing = new CubicEase { EasingMode = EasingMode.EaseOut };
        var widthAnim = new DoubleAnimation
        {
            From = startWidth,
            To = 0,
            Duration = new Duration(TimeSpan.FromMilliseconds(200)),
            EasingFunction = easing
        };

        widthAnim.Completed += (_, _) =>
        {
            if (tabToReturn != null)
                ReturnTabToPrimaryHost(tabToReturn);

            SplitCardBorder.BeginAnimation(WidthProperty, null);
            SplitCardBorder.BeginAnimation(OpacityProperty, null);
            SplitCardBorder.Width = double.NaN;
            SplitCardBorder.Opacity = 1;
            SplitCardBorder.Visibility = Visibility.Collapsed;
            SplitPaneColumn.Width = new GridLength(0);
            PrimaryPaneColumn.Width = new GridLength(1, GridUnitType.Star);
            RefreshSplitAndPrimaryRoundedRegions();
        };

        var opacityAnim = new DoubleAnimation
        {
            From = SplitCardBorder.Opacity,
            To = 0,
            Duration = new Duration(TimeSpan.FromMilliseconds(180)),
            EasingFunction = easing
        };

        SplitCardBorder.BeginAnimation(WidthProperty, widthAnim);
        SplitCardBorder.BeginAnimation(OpacityProperty, opacityAnim);
    }

    private void SwapSplitViewPanes()
    {
        if (_splitTab == null || _activeTab == null) return;

        var oldActive = _activeTab;
        var oldSplit = _splitTab;

        oldActive.IsActive = false;
        _splitTab = oldActive;
        _activeTab = oldSplit;
        _activeTab.IsActive = true;
        _activeSpace.LastActiveTab = _activeTab;

        if (oldActive.WebView != null)
        {
            AttachWebViewToHost(oldActive, oldActive.WebView);
            oldActive.WebView.Visibility = Visibility.Visible;
        }

        if (oldSplit.WebView != null)
        {
            AttachWebViewToHost(oldSplit, oldSplit.WebView);
            oldSplit.WebView.Visibility = Visibility.Visible;
        }

        NewTabOverlay.Visibility = _activeTab.IsNewTabPage ? Visibility.Visible : Visibility.Collapsed;
        SplitTitleText.Text = _splitTab.Title;
        SyncChromeWithActiveTab();
        RefreshSplitAndPrimaryRoundedRegions();
        ScheduleStateSave();
    }

    private void RefreshSplitAndPrimaryRoundedRegions()
    {
        _ = Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
        {
            if (_activeTab is { IsNewTabPage: false, WebView: not null })
                ApplyRoundedRegion(_activeTab.WebView);
            if (_splitTab?.WebView != null)
                ApplyRoundedRegion(_splitTab.WebView);
        });
    }

    private void SplitGridSplitter_DragCompleted(object sender, System.Windows.Controls.Primitives.DragCompletedEventArgs e)
        => RefreshSplitAndPrimaryRoundedRegions();

    private void SplitCardBorder_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (_splitTab?.WebView != null && _splitTab.WebView.Visibility == Visibility.Visible)
            ApplyRoundedRegion(_splitTab.WebView);
    }

    private void MenuOpenSplitView_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is BrowserTab tab)
            _ = ObserveAsync(OpenInSplitViewAsync(tab), "Vista dividida");
    }

    private void BtnSwapSplitView_Click(object sender, RoutedEventArgs e) => SwapSplitViewPanes();

    private void BtnCloseSplitView_Click(object sender, RoutedEventArgs e) => CloseSplitView();
}
