using System.Windows;
using System.Windows.Controls;
using System.Windows.Shell;
using Microsoft.Web.WebView2.Wpf;

namespace SearchWin;

public partial class MainWindow
{
    private WebView2? _fullView;
    private Panel? _originalHost;
    private WindowState _beforeFullScreen;
    internal bool IsBrowserFullScreen => _fullView != null;

    private void WatchFullScreen(WebView2 view)
    {
        var core = view.CoreWebView2;
        core.ContainsFullScreenElementChanged += (_, _) =>
        {
            if (_closing || view.CoreWebView2 != core) return;
            if (core.ContainsFullScreenElement) EnterFullScreen(view);
            else if (view == _fullView) LeaveFullScreen();
        };
        core.NavigationStarting += (_, _) =>
        {
            if (view == _fullView) LeaveFullScreen();
        };
        core.ProcessFailed += (_, _) =>
        {
            if (view == _fullView) LeaveFullScreen();
        };
    }

    private void EnterFullScreen(WebView2 view)
    {
        if (_fullView != null || !view.IsVisible || WindowState == WindowState.Minimized ||
            view.Parent is not Panel host) return;
        if (_isSidebarHoverExpanded) HideHoverSidebarOverlay(immediate: true);
        _edgePollTimer.Stop();
        _beforeFullScreen = WindowState;
        _originalHost = host;
        _fullView = view;
        host.Children.Remove(view);
        FullScreenHost.Children.Add(view);
        FullScreenHost.Visibility = Visibility.Visible;
        BodyGrid.Visibility = Visibility.Collapsed;
        var chrome = WindowChrome.GetWindowChrome(this);
        chrome.CaptionHeight = 0;
        chrome.ResizeBorderThickness = new Thickness(0);
        // Volver a solicitar WM_GETMINMAXINFO aun si ya está maximizada.
        WindowState = WindowState.Normal;
        WindowState = WindowState.Maximized;
        SizeChanged += FullScreenSizeChanged;
        FullScreenHost.Margin = Helpers.NativeWindowHelper.MonitorInsets(this);
        ApplyRoundedRegion(view);
        view.Focus();
    }

    private void FullScreenSizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (WindowState == WindowState.Maximized)
            FullScreenHost.Margin = Helpers.NativeWindowHelper.MonitorInsets(this);
    }

    private void LeaveFullScreen()
    {
        if (_fullView is not { } view || _originalHost == null) return;
        if (!_closing && view.CoreWebView2?.ContainsFullScreenElement == true)
            _ = ObserveAsync(view.ExecuteScriptAsync("if(document.fullscreenElement) document.exitFullscreen()"), "Salir de pantalla completa");

        SizeChanged -= FullScreenSizeChanged;
        bool minimized = WindowState == WindowState.Minimized;
        WindowState = WindowState.Normal;
        _fullView = null;
        FullScreenHost.Children.Remove(view);
        _originalHost.Children.Add(view);
        _originalHost = null;
        BodyGrid.Visibility = Visibility.Visible;
        FullScreenHost.Visibility = Visibility.Collapsed;
        var chrome = WindowChrome.GetWindowChrome(this);
        chrome.CaptionHeight = 36;
        chrome.ResizeBorderThickness = new Thickness(6);
        WindowState = _beforeFullScreen;
        if (minimized) WindowState = WindowState.Minimized;
        if (_closing) return;
        if (!_isSidebarPinnedOpen && IsActive && !minimized) _edgePollTimer.Start();
        ApplyRoundedRegion(view);
        if (!minimized) view.Focus();
    }
}
