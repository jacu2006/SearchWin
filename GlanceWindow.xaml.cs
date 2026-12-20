using System.Windows;
using System.Windows.Input;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
using SearchWin.Helpers;
using SearchWin.Services;

namespace SearchWin;

public partial class GlanceWindow : Window
{
    private const double CardCornerRadius = 11.0;

    private readonly string _initialUrl;
    private readonly CoreWebView2Environment _environment;
    private readonly AdBlockService _adBlockService;
    private readonly Action<string> _openInTabCallback;
    private WebView2? _webView;
    private string _currentUrl;

    public GlanceWindow(
        Window owner,
        Rect targetBoundsInDips,
        string url,
        CoreWebView2Environment environment,
        AdBlockService adBlockService,
        Action<string> openInTabCallback)
    {
        InitializeComponent();

        Owner = owner;
        Left = targetBoundsInDips.Left;
        Top = targetBoundsInDips.Top;
        Width = targetBoundsInDips.Width;
        Height = targetBoundsInDips.Height;

        GlanceCardBorder.Width = Math.Max(320, targetBoundsInDips.Width * 0.84);
        GlanceCardBorder.Height = Math.Max(240, targetBoundsInDips.Height * 0.84);

        _initialUrl = AdBlockService.StripTrackingParameters(url);
        _currentUrl = _initialUrl;
        _environment = environment;
        _adBlockService = adBlockService;
        _openInTabCallback = openInTabCallback;

        UpdateDomainLabel(_initialUrl);
        Loaded += GlanceWindow_Loaded;
    }

    private async void GlanceWindow_Loaded(object sender, RoutedEventArgs e)
    {
        _webView = new WebView2
        {
            DefaultBackgroundColor = System.Drawing.Color.White
        };

        _webView.SizeChanged += WebView_SizeChanged;
        _webView.KeyDown += WebView_KeyDown;
        GlanceWebViewHost.Children.Add(_webView);

        var view = _webView;
        try { await view.EnsureCoreWebView2Async(_environment); }
        catch (Exception ex)
        {
            if (_webView != view) return;
            System.Diagnostics.Trace.TraceError("Glance: {0} (0x{1:X8})", ex.GetType().Name, ex.HResult);
            Close();
            return;
        }
        if (_webView != view || view.CoreWebView2 == null) return;

        _webView.CoreWebView2.Settings.IsStatusBarEnabled = false;
        _webView.CoreWebView2.AddWebResourceRequestedFilter("*", CoreWebView2WebResourceContext.All);
        _webView.CoreWebView2.WebResourceRequested += CoreWebView2_WebResourceRequested;
        _webView.CoreWebView2.SourceChanged += CoreWebView2_SourceChanged;
        _webView.CoreWebView2.PermissionRequested += CoreWebView2_PermissionRequested;

        _webView.CoreWebView2.Navigate(_initialUrl);
        ApplyRoundedRegion();
    }

    private void CoreWebView2_WebResourceRequested(object? sender, CoreWebView2WebResourceRequestedEventArgs e)
    {
        if (_webView?.CoreWebView2 == null) return;

        if (Uri.TryCreate(e.Request.Uri, UriKind.Absolute, out var uri) && _adBlockService.ShouldBlock(uri))
        {
            e.Response = _webView.CoreWebView2.Environment.CreateWebResourceResponse(null, 403, "Blocked", "");
        }
    }

    private void CoreWebView2_SourceChanged(object? sender, CoreWebView2SourceChangedEventArgs e)
    {
        if (_webView?.Source != null)
        {
            _currentUrl = _webView.Source.ToString();
            UpdateDomainLabel(_currentUrl);
        }
    }

    private static void CoreWebView2_PermissionRequested(object? sender, CoreWebView2PermissionRequestedEventArgs e)
    {
        if (e.PermissionKind == CoreWebView2PermissionKind.Notifications)
            e.State = CoreWebView2PermissionState.Deny;
    }

    private void UpdateDomainLabel(string url)
    {
        if (Uri.TryCreate(url, UriKind.Absolute, out var uri) && !string.IsNullOrEmpty(uri.Host))
            DomainText.Text = uri.Host;
        else
            DomainText.Text = url;
    }

    private void WebView_SizeChanged(object sender, SizeChangedEventArgs e) => ApplyRoundedRegion();

    private void GlanceCardBorder_SizeChanged(object sender, SizeChangedEventArgs e) => ApplyRoundedRegion();

    private void ApplyRoundedRegion()
    {
        if (_webView == null || _webView.Handle == IntPtr.Zero ||
            _webView.ActualWidth <= 0 || _webView.ActualHeight <= 0)
            return;

        NativeWindowHelper.ApplyRoundedCornersToHwnd(
            _webView.Handle,
            this,
            _webView.ActualWidth,
            _webView.ActualHeight,
            CardCornerRadius);
    }

    private void WebView_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            e.Handled = true;
            Close();
        }
    }

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            e.Handled = true;
            Close();
        }
    }

    private void BackdropGrid_MouseLeftButtonDown(object sender, MouseButtonEventArgs e) => Close();

    private void GlanceCardBorder_MouseLeftButtonDown(object sender, MouseButtonEventArgs e) => e.Handled = true;

    private void BtnOpenInTab_Click(object sender, RoutedEventArgs e)
    {
        string targetUrl = _currentUrl;
        Close();
        _openInTabCallback(targetUrl);
    }

    private void BtnClose_Click(object sender, RoutedEventArgs e) => Close();

    private void Window_Closed(object? sender, EventArgs e)
    {
        if (_webView != null)
        {
            _webView.SizeChanged -= WebView_SizeChanged;
            _webView.KeyDown -= WebView_KeyDown;

            if (_webView.CoreWebView2 != null)
            {
                _webView.CoreWebView2.WebResourceRequested -= CoreWebView2_WebResourceRequested;
                _webView.CoreWebView2.SourceChanged -= CoreWebView2_SourceChanged;
                _webView.CoreWebView2.PermissionRequested -= CoreWebView2_PermissionRequested;
            }

            GlanceWebViewHost.Children.Remove(_webView);
            _webView.Dispose();
            _webView = null;
        }
    }
}
