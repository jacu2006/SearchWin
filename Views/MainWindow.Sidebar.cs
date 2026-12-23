using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Microsoft.Web.WebView2.Wpf;
using SearchWin.Helpers;

namespace SearchWin;

public partial class MainWindow
{
    private const double SidebarExpandedWidth = 250.0;
    private static readonly Duration SidebarAnimationDuration = new(TimeSpan.FromMilliseconds(220));
    private Window? _sidebarOverlayWindow;
    private Border? _sidebarOverlayHost;
    private bool IsSidebarOnRight =>
        string.Equals(_appSettings.SidebarPosition, "Right", StringComparison.OrdinalIgnoreCase);

    private ColumnDefinition ActiveEdgeTriggerColumn => IsSidebarOnRight ? BodyCol2 : BodyCol1;

    private bool _isSidebarPinnedOpen = true;
    private bool _isSidebarHoverExpanded;
    private int _openContextMenus;

    private void WebCardBorder_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (_activeTab is { IsNewTabPage: false, WebView: not null })
            ApplyRoundedRegion(_activeTab.WebView);
    }

    private void ApplyRoundedRegion(WebView2 webView)
    {
        if (webView.Handle == IntPtr.Zero || webView.ActualWidth <= 0 || webView.ActualHeight <= 0)
            return;

        double radius = webView == _fullView || IsEdgeToEdgeActive ? 0.0 : CardCornerRadius;

        NativeWindowHelper.ApplyRoundedCornersToHwnd(
            webView.Handle,
            this,
            webView.ActualWidth,
            webView.ActualHeight,
            radius);
    }

    private void AnimateSidebar(bool show)
    {
        double targetWidth = show ? SidebarExpandedWidth : 0.0;
        double targetOpacity = show ? 1.0 : 0.0;

        SidebarContainer.IsHitTestVisible = show;
        ActiveEdgeTriggerColumn.Width = (!show && !_isSidebarPinnedOpen) ? new GridLength(8) : new GridLength(0);
        WebCardBorder.Margin = new Thickness(0);

        if (AnimationsDisabled)
        {
            SidebarContainer.BeginAnimation(WidthProperty, null);
            SidebarContainer.BeginAnimation(OpacityProperty, null);
            SidebarContainer.Width = targetWidth;
            SidebarContainer.Opacity = targetOpacity;
            RefreshSplitAndPrimaryRoundedRegions();
            return;
        }

        var easing = new CubicEase { EasingMode = EasingMode.EaseOut };

        var widthAnim = new DoubleAnimation
        {
            To = targetWidth,
            Duration = SidebarAnimationDuration,
            EasingFunction = easing
        };

        widthAnim.Completed += (_, _) => RefreshSplitAndPrimaryRoundedRegions();

        var opacityAnim = new DoubleAnimation
        {
            To = targetOpacity,
            Duration = SidebarAnimationDuration,
            EasingFunction = easing
        };

        SidebarContainer.BeginAnimation(WidthProperty, widthAnim);
        SidebarContainer.BeginAnimation(OpacityProperty, opacityAnim);
    }

    private bool IsSearchWinForeground()
        => IsActive ||
           (_sidebarOverlayWindow?.IsActive == true) ||
           (_activeGlanceWindow?.IsActive == true) ||
           (_downloadsWindow?.IsActive == true) ||
           (_settingsWindow?.IsActive == true);

    private void EnsureSidebarParentedTo(Border targetHost)
    {
        if (SidebarPanel.Parent == targetHost)
            return;

        if (SidebarPanel.Parent is Border currentHost)
            currentHost.Child = null;

        targetHost.Child = SidebarPanel;
    }

    private void EnsureSidebarOverlayWindow()
    {
        if (_sidebarOverlayWindow != null)
            return;

        _sidebarOverlayHost = new Border
        {
            Width = SidebarExpandedWidth,
            HorizontalAlignment = IsSidebarOnRight ? HorizontalAlignment.Left : HorizontalAlignment.Right,
            Background = Brushes.Transparent,
            BorderBrush = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#2E2E34")),
            BorderThickness = IsSidebarOnRight ? new Thickness(1, 0, 0, 0) : new Thickness(0, 0, 1, 0)
        };

        var rootClipGrid = new Grid { ClipToBounds = true };
        rootClipGrid.Children.Add(_sidebarOverlayHost);

        _sidebarOverlayWindow = new Window
        {
            Owner = this,
            WindowStyle = WindowStyle.None,
            ResizeMode = ResizeMode.NoResize,
            ShowInTaskbar = false,
            Topmost = false,
            ShowActivated = false,
            Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#141417")),
            Foreground = Foreground,
            Content = rootClipGrid
        };

        _sidebarOverlayWindow.SourceInitialized += (_, _) =>
        {
            if (_sidebarOverlayWindow != null && !NativeWindowHelper.TryEnableWindows11Mica(_sidebarOverlayWindow))
            {
                _sidebarOverlayWindow.Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#141417"));
            }
        };

        _sidebarOverlayWindow.PreviewKeyDown += SidebarOverlayWindow_PreviewKeyDown;
        _sidebarOverlayWindow.PreviewKeyUp += Window_PreviewKeyUp;
        _sidebarOverlayWindow.MouseEnter += SidebarContainer_MouseEnter;
        _sidebarOverlayWindow.MouseLeave += SidebarContainer_MouseLeave;
        _sidebarOverlayWindow.Deactivated += (_, _) => ScheduleForegroundCheck();
    }

    private void SidebarOverlayWindow_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            e.Handled = true;
            ClearShortcutBadges();
            HideHoverSidebarOverlay();
            Activate();
            return;
        }

        Window_PreviewKeyDown(sender, e);
    }

    private (double BodyLeft, double BodyTop, double BodyWidth, double BodyHeight) GetBodyRectInDips()
    {
        Point topLeftPx = BodyGrid.PointToScreen(new Point(0, 0));
        var source = PresentationSource.FromVisual(this);
        double scaleX = source?.CompositionTarget?.TransformToDevice.M11 ?? 1.0;
        double scaleY = source?.CompositionTarget?.TransformToDevice.M22 ?? 1.0;

        return (
            topLeftPx.X / scaleX,
            topLeftPx.Y / scaleY,
            BodyGrid.ActualWidth,
            BodyGrid.ActualHeight);
    }

    private void SyncOverlayWindowBounds(bool setFullWidth)
    {
        if (_sidebarOverlayWindow == null) return;

        var (bodyLeft, bodyTop, bodyWidth, bodyHeight) = GetBodyRectInDips();
        double targetWidth = setFullWidth ? SidebarExpandedWidth : _sidebarOverlayWindow.Width;

        if (_sidebarOverlayHost != null)
        {
            _sidebarOverlayHost.HorizontalAlignment = IsSidebarOnRight ? HorizontalAlignment.Left : HorizontalAlignment.Right;
            _sidebarOverlayHost.BorderThickness = IsSidebarOnRight ? new Thickness(1, 0, 0, 0) : new Thickness(0, 0, 1, 0);
        }

        _sidebarOverlayWindow.Top = bodyTop;
        _sidebarOverlayWindow.Height = Math.Max(200, bodyHeight - (IsEdgeToEdgeActive ? 0 : 8));
        _sidebarOverlayWindow.Left = IsSidebarOnRight ? (bodyLeft + bodyWidth - targetWidth) : bodyLeft;
        if (setFullWidth)
            _sidebarOverlayWindow.Width = SidebarExpandedWidth;
    }

    private void ShowHoverSidebarOverlay(bool activate = false)
    {
        if (_isSidebarPinnedOpen)
            return;

        _sidebarHideTimer.Stop();
        _isSidebarHoverExpanded = true;

        EnsureSidebarOverlayWindow();
        EnsureSidebarParentedTo(_sidebarOverlayHost!);

        bool wasVisible = _sidebarOverlayWindow!.IsVisible;
        _sidebarOverlayWindow.BeginAnimation(WidthProperty, null);
        _sidebarOverlayWindow.BeginAnimation(LeftProperty, null);

        var (bodyLeft, bodyTop, bodyWidth, bodyHeight) = GetBodyRectInDips();
        double startWidth = wasVisible ? _sidebarOverlayWindow.Width : 24.0;
        double startLeft = IsSidebarOnRight ? (bodyLeft + bodyWidth - startWidth) : bodyLeft;
        double endLeft = IsSidebarOnRight ? (bodyLeft + bodyWidth - SidebarExpandedWidth) : bodyLeft;

        if (_sidebarOverlayHost != null)
        {
            _sidebarOverlayHost.HorizontalAlignment = IsSidebarOnRight ? HorizontalAlignment.Left : HorizontalAlignment.Right;
            _sidebarOverlayHost.BorderThickness = IsSidebarOnRight ? new Thickness(1, 0, 0, 0) : new Thickness(0, 0, 1, 0);
        }

        _sidebarOverlayWindow.Top = bodyTop;
        _sidebarOverlayWindow.Height = Math.Max(200, bodyHeight - (IsEdgeToEdgeActive ? 0 : 8));

        if (AnimationsDisabled)
        {
            _sidebarOverlayWindow.ShowActivated = activate;
            _sidebarOverlayWindow.Left = endLeft;
            _sidebarOverlayWindow.Width = SidebarExpandedWidth;
            if (!wasVisible)
                _sidebarOverlayWindow.Show();
            else if (activate)
                _sidebarOverlayWindow.Activate();
            return;
        }

        if (!wasVisible)
        {
            _sidebarOverlayWindow.ShowActivated = activate;
            _sidebarOverlayWindow.Left = startLeft;
            _sidebarOverlayWindow.Width = startWidth;
            _sidebarOverlayWindow.Show();
        }
        else if (activate)
        {
            _sidebarOverlayWindow.Activate();
        }

        var easing = new CubicEase { EasingMode = EasingMode.EaseOut };
        var duration = new Duration(TimeSpan.FromMilliseconds(180));
        var widthAnim = new DoubleAnimation
        {
            From = startWidth,
            To = SidebarExpandedWidth,
            Duration = duration,
            EasingFunction = easing
        };

        widthAnim.Completed += (_, _) =>
        {
            if (_isSidebarHoverExpanded && _sidebarOverlayWindow != null)
            {
                _sidebarOverlayWindow.BeginAnimation(WidthProperty, null);
                _sidebarOverlayWindow.BeginAnimation(LeftProperty, null);
                _sidebarOverlayWindow.Width = SidebarExpandedWidth;
                _sidebarOverlayWindow.Left = endLeft;
            }
        };

        _sidebarOverlayWindow.BeginAnimation(WidthProperty, widthAnim);
        if (IsSidebarOnRight)
        {
            var leftAnim = new DoubleAnimation
            {
                From = startLeft,
                To = endLeft,
                Duration = duration,
                EasingFunction = easing
            };
            _sidebarOverlayWindow.BeginAnimation(LeftProperty, leftAnim);
        }
    }

    private void HideHoverSidebarOverlay(bool immediate = false)
    {
        _sidebarHideTimer.Stop();
        _isSidebarHoverExpanded = false;

        if (_sidebarOverlayWindow == null || !_sidebarOverlayWindow.IsVisible)
            return;

        _sidebarOverlayWindow.BeginAnimation(WidthProperty, null);
        _sidebarOverlayWindow.BeginAnimation(LeftProperty, null);

        if (immediate || AnimationsDisabled)
        {
            _sidebarOverlayWindow.Hide();
            return;
        }

        double currentWidth = _sidebarOverlayWindow.ActualWidth > 0
            ? _sidebarOverlayWindow.ActualWidth
            : SidebarExpandedWidth;

        var (bodyLeft, _, bodyWidth, _) = GetBodyRectInDips();
        double endWidth = 16.0;
        double startLeft = _sidebarOverlayWindow.Left;
        double endLeft = IsSidebarOnRight ? (bodyLeft + bodyWidth - endWidth) : bodyLeft;

        var easing = new CubicEase { EasingMode = EasingMode.EaseOut };
        var duration = new Duration(TimeSpan.FromMilliseconds(150));
        var slideOut = new DoubleAnimation
        {
            From = currentWidth,
            To = endWidth,
            Duration = duration,
            EasingFunction = easing
        };

        slideOut.Completed += (_, _) =>
        {
            if (!_isSidebarHoverExpanded && !_isSidebarPinnedOpen && _sidebarOverlayWindow != null)
            {
                _sidebarOverlayWindow.BeginAnimation(WidthProperty, null);
                _sidebarOverlayWindow.BeginAnimation(LeftProperty, null);
                _sidebarOverlayWindow.Hide();
            }
        };

        _sidebarOverlayWindow.BeginAnimation(WidthProperty, slideOut);
        if (IsSidebarOnRight)
        {
            var leftAnim = new DoubleAnimation
            {
                From = startLeft,
                To = endLeft,
                Duration = duration,
                EasingFunction = easing
            };
            _sidebarOverlayWindow.BeginAnimation(LeftProperty, leftAnim);
        }
    }

    private void ScheduleForegroundCheck()
    {
        _ = Dispatcher.BeginInvoke(DispatcherPriority.Background, () =>
        {
            if (!IsSearchWinForeground())
                ClearShortcutBadges();

            if (!_isSidebarPinnedOpen && _isSidebarHoverExpanded &&
                !IsSearchWinForeground() &&
                _openContextMenus == 0 && !_isDraggingTab)
            {
                HideHoverSidebarOverlay(immediate: true);
            }
        });
    }

    private void ToggleSidebarPinned()
    {
        _sidebarHideTimer.Stop();
        _isSidebarPinnedOpen = !_isSidebarPinnedOpen;
        _isSidebarHoverExpanded = false;

        if (_isSidebarPinnedOpen)
        {
            _edgePollTimer.Stop();
            HideHoverSidebarOverlay(immediate: true);
            EnsureSidebarParentedTo(SidebarContainer);
            AnimateSidebar(true);
        }
        else
        {
            EnsureSidebarParentedTo(SidebarContainer);
            _edgePollTimer.Start();
            AnimateSidebar(false);
        }
    }

    private void BtnToggleSidebar_Click(object sender, RoutedEventArgs e) => ToggleSidebarPinned();

    private void EdgePollTimer_Tick(object? sender, EventArgs e)
    {
        if (_showShortcutBadges && (Keyboard.Modifiers & ModifierKeys.Control) == 0)
            ClearShortcutBadges();

        if (_fullView != null || _isSidebarPinnedOpen || WindowState == WindowState.Minimized)
        {
            _edgePollTimer.Stop();
            return;
        }

        bool appIsForeground = IsSearchWinForeground();
        if (!appIsForeground)
        {
            _edgePollTimer.Stop();
            if (_isSidebarHoverExpanded && _openContextMenus == 0 && !_isDraggingTab)
                HideHoverSidebarOverlay(immediate: true);
            return;
        }

        if (!NativeWindowHelper.TryGetCursorPositionInDips(this, out var pt))
            return;

        bool withinVerticalBounds = pt.Y >= 36 && pt.Y <= ActualHeight;
        bool onTriggerEdge = IsSidebarOnRight
            ? (pt.X >= ActualWidth - 10 && pt.X <= ActualWidth)
            : (pt.X >= 0 && pt.X <= 10);

        if (!_isSidebarHoverExpanded)
        {
            if (IsActive && withinVerticalBounds && onTriggerEdge)
            {
                ShowHoverSidebarOverlay(activate: false);
            }
        }
        else
        {
            if (ShouldKeepHoverSidebarOpen(pt))
            {
                _sidebarHideTimer.Stop();
            }
            else if (!_sidebarHideTimer.IsEnabled)
            {
                _sidebarHideTimer.Start();
            }
        }
    }

    private bool IsCursorInSidebarZone(Point cursorInWindowDips)
    {
        if (cursorInWindowDips.Y < 36 || cursorInWindowDips.Y > ActualHeight)
            return false;

        return IsSidebarOnRight
            ? (cursorInWindowDips.X >= ActualWidth - SidebarExpandedWidth - 8 && cursorInWindowDips.X <= ActualWidth)
            : (cursorInWindowDips.X >= 0 && cursorInWindowDips.X <= SidebarExpandedWidth + 8);
    }

    private bool ShouldKeepHoverSidebarOpen(Point cursorInWindowDips)
    {
        if (!IsSearchWinForeground())
            return false;

        if (_openContextMenus > 0 || _isDraggingTab)
            return true;

        bool overlayHasFocus = _sidebarOverlayWindow?.IsActive == true;
        if (overlayHasFocus &&
            (UrlBox.IsKeyboardFocusWithin || NewSpaceNameBox.IsKeyboardFocusWithin ||
             SyncDbUrlBox.IsKeyboardFocusWithin || SyncTokenBox.IsKeyboardFocusWithin ||
             NewSpacePanel.Visibility == Visibility.Visible ||
             SyncSettingsPanel.Visibility == Visibility.Visible))
            return true;

        return IsCursorInSidebarZone(cursorInWindowDips);
    }

    private void LeftEdgeTrigger_MouseEnter(object sender, MouseEventArgs e)
    {
        if (!_isSidebarPinnedOpen && !_isSidebarHoverExpanded && IsActive)
        {
            ShowHoverSidebarOverlay(activate: false);
        }
    }

    private void SidebarContainer_MouseEnter(object sender, MouseEventArgs e)
    {
        _sidebarHideTimer.Stop();
    }

    private void SidebarContainer_MouseLeave(object sender, MouseEventArgs e)
    {
        if (!_isSidebarPinnedOpen && _isSidebarHoverExpanded)
        {
            if (NativeWindowHelper.TryGetCursorPositionInDips(this, out var pt) && ShouldKeepHoverSidebarOpen(pt))
                return;

            _sidebarHideTimer.Stop();
            _sidebarHideTimer.Start();
        }
    }

    private void SidebarHideTimer_Tick(object? sender, EventArgs e)
    {
        _sidebarHideTimer.Stop();

        if (_isSidebarPinnedOpen || !_isSidebarHoverExpanded)
            return;

        if (NativeWindowHelper.TryGetCursorPositionInDips(this, out var pt) && ShouldKeepHoverSidebarOpen(pt))
            return;

        HideHoverSidebarOverlay();
    }

    private void CollapseHoverSidebarIfNeeded()
    {
        if (!_isSidebarPinnedOpen && _isSidebarHoverExpanded)
        {
            if (!NativeWindowHelper.TryGetCursorPositionInDips(this, out var pt) || !IsCursorInSidebarZone(pt))
            {
                HideHoverSidebarOverlay();
            }
        }
    }

    private void SidebarInput_LostKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (!_isSidebarPinnedOpen && _isSidebarHoverExpanded)
        {
            _sidebarHideTimer.Stop();
            _sidebarHideTimer.Start();
        }
    }

    private void BodyGrid_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (_sidebarOverlayWindow?.IsVisible == true)
        {
            SyncOverlayWindowBounds(setFullWidth: true);
        }
    }

    private void Window_LocationChanged(object? sender, EventArgs e)
    {
        if (_sidebarOverlayWindow?.IsVisible == true)
        {
            SyncOverlayWindowBounds(setFullWidth: false);
        }
    }

    private void Window_Deactivated(object? sender, EventArgs e) => ScheduleForegroundCheck();

    private void TabContextMenu_Opened(object sender, RoutedEventArgs e)
    {
        _openContextMenus++;
        _sidebarHideTimer.Stop();
    }

    private void TabContextMenu_Closed(object sender, RoutedEventArgs e)
    {
        _openContextMenus = Math.Max(0, _openContextMenus - 1);
        if (!_isSidebarPinnedOpen && _isSidebarHoverExpanded && !SidebarContainer.IsMouseOver)
        {
            _sidebarHideTimer.Stop();
            _sidebarHideTimer.Start();
        }
    }

    private void ApplySidebarPosition()
    {
        bool right = IsSidebarOnRight;

        if (right)
        {
            BodyCol0.Width = GridLength.Auto;
            BodyCol1.Width = new GridLength(1, GridUnitType.Star);
            BodyCol2.Width = _isSidebarPinnedOpen ? new GridLength(0) : new GridLength(8);
            BodyCol3.Width = GridLength.Auto;

            Grid.SetColumn(AiPanelContainer, 0);
            Grid.SetColumn(WorkspaceGrid, 1);
            Grid.SetColumn(LeftEdgeTrigger, 2);
            Grid.SetColumn(SidebarContainer, 3);

            SidebarPanel.HorizontalAlignment = HorizontalAlignment.Right;
            AiCardBorder.HorizontalAlignment = HorizontalAlignment.Left;
            AiCardBorder.Margin = new Thickness(8, 0, 0, 8);
        }
        else
        {
            BodyCol0.Width = GridLength.Auto;
            BodyCol1.Width = _isSidebarPinnedOpen ? new GridLength(0) : new GridLength(8);
            BodyCol2.Width = new GridLength(1, GridUnitType.Star);
            BodyCol3.Width = GridLength.Auto;

            Grid.SetColumn(SidebarContainer, 0);
            Grid.SetColumn(LeftEdgeTrigger, 1);
            Grid.SetColumn(WorkspaceGrid, 2);
            Grid.SetColumn(AiPanelContainer, 3);

            SidebarPanel.HorizontalAlignment = HorizontalAlignment.Left;
            AiCardBorder.HorizontalAlignment = HorizontalAlignment.Right;
            AiCardBorder.Margin = new Thickness(0, 0, 8, 8);
        }

        if (_sidebarOverlayWindow?.IsVisible == true)
            SyncOverlayWindowBounds(setFullWidth: true);
    }
}
