using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace SearchWin;

public partial class MainWindow
{
    private const double AiPanelExpandedWidth = 380.0;
    private WebView2? _aiWebView;
    private bool _aiPanelVisible;
    private string _currentAiUrl = "https://gemini.google.com";

    private async Task ToggleAiPanelAsync()
    {
        _aiPanelVisible = !_aiPanelVisible;
        bool opening = _aiPanelVisible;

        if (opening)
        {
            if (_aiWebView?.CoreWebView2?.IsSuspended == true) _aiWebView.CoreWebView2.Resume();
            AiPanelContainer.Visibility = Visibility.Visible;
            AiPanelContainer.IsHitTestVisible = true;
            if (_aiWebView != null)
                _aiWebView.Visibility = Visibility.Collapsed;
        }
        else
        {
            AiPanelContainer.IsHitTestVisible = false;
            // Ocultar el HWND inmediatamente para que nunca quede superpuesto por Airspace
            if (_aiWebView != null)
                _aiWebView.Visibility = Visibility.Collapsed;
        }

        if (AnimationsDisabled)
        {
            AiPanelContainer.BeginAnimation(WidthProperty, null);
            AiPanelContainer.BeginAnimation(OpacityProperty, null);
            AiPanelContainer.Width = opening ? AiPanelExpandedWidth : 0.0;
            AiPanelContainer.Opacity = opening ? 1.0 : 0.0;
            AiPanelContainer.Visibility = opening ? Visibility.Visible : Visibility.Collapsed;

            if (opening && _aiWebView == null)
                await InitializeAiWebViewAsync();

            if (_aiWebView != null)
            {
                _aiWebView.Visibility = _aiPanelVisible ? Visibility.Visible : Visibility.Collapsed;
                if (opening)
                    ApplyRoundedRegion(_aiWebView);
            }

            RefreshSplitAndPrimaryRoundedRegions();
            return;
        }

        var easing = new CubicEase { EasingMode = EasingMode.EaseOut };
        var widthAnim = new DoubleAnimation
        {
            To = opening ? AiPanelExpandedWidth : 0.0,
            Duration = SidebarAnimationDuration,
            EasingFunction = easing
        };

        widthAnim.Completed += (_, _) =>
        {
            if (!_aiPanelVisible)
            {
                AiPanelContainer.Visibility = Visibility.Collapsed;
                if (_aiWebView != null)
                    _aiWebView.Visibility = Visibility.Collapsed;
            }
            else if (_aiWebView != null)
            {
                _aiWebView.Visibility = Visibility.Visible;
                ApplyRoundedRegion(_aiWebView);
            }

            RefreshSplitAndPrimaryRoundedRegions();
        };

        var opacityAnim = new DoubleAnimation
        {
            To = opening ? 1.0 : 0.0,
            Duration = SidebarAnimationDuration,
            EasingFunction = easing
        };

        AiPanelContainer.BeginAnimation(WidthProperty, widthAnim);
        AiPanelContainer.BeginAnimation(OpacityProperty, opacityAnim);

        if (opening && _aiWebView == null)
        {
            await InitializeAiWebViewAsync();
        }
    }

    private async Task InitializeAiWebViewAsync()
    {
        _aiWebView = new WebView2
        {
            DefaultBackgroundColor = System.Drawing.Color.FromArgb(255, 24, 24, 27),
            Visibility = _aiPanelVisible ? Visibility.Visible : Visibility.Collapsed
        };

        _aiWebView.SizeChanged += AiWebView_SizeChanged;
        _aiWebView.KeyDown += TabWebView_KeyDown;
        AiWebViewHostGrid.Children.Add(_aiWebView);

        var view = _aiWebView;
        try
        {
            var sharedEnv = await _profiles.GetSharedAsync();
            if (_closing || _aiWebView != view) return;
            await view.EnsureCoreWebView2Async(sharedEnv);
            if (_closing || _aiWebView != view) return;
        }
        catch (Exception ex)
        {
            if (_closing || _aiWebView != view) return;
            ReportFailure("Panel de IA", ex);
            AiWebViewHostGrid.Children.Remove(view);
            _aiWebView = null;
            view.Dispose();
            return;
        }

        if (_aiWebView.CoreWebView2 != null)
        {
            _aiWebView.CoreWebView2.Settings.IsStatusBarEnabled = false;
            _aiWebView.CoreWebView2.AddWebResourceRequestedFilter("*", CoreWebView2WebResourceContext.All);
            _aiWebView.CoreWebView2.WebResourceRequested += (s, e) => HandleWebResourceRequested(view, e);
            _aiWebView.CoreWebView2.PermissionRequested += CoreWebView2_PermissionRequested;
            WatchFullScreen(view);
            _aiActivity = new Services.PageActivity(view.CoreWebView2);
            await view.CoreWebView2.AddScriptToExecuteOnDocumentCreatedAsync(Services.PageActivity.Install);
            if (_closing || view != _aiWebView) return;
            view.CoreWebView2.Navigate(_currentAiUrl);
        }

        if (_aiPanelVisible)
            ApplyRoundedRegion(_aiWebView);
    }

    private void AiWebView_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (_aiWebView != null && _aiPanelVisible)
            ApplyRoundedRegion(_aiWebView);
    }

    private void AiCardBorder_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (_aiWebView != null && _aiPanelVisible)
            ApplyRoundedRegion(_aiWebView);
    }

    private async void BtnAiPanelToggle_Click(object sender, RoutedEventArgs e) => await ToggleAiPanelAsync();

    private async void BtnAiProvider_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button btn || btn.Tag is not string url) return;

        _currentAiUrl = url;
        UpdateAiProviderButtonStyles(btn);

        if (_aiWebView == null)
            await InitializeAiWebViewAsync();
        else if (_aiWebView.CoreWebView2 != null)
            _aiWebView.CoreWebView2.Navigate(url);
    }

    private void UpdateAiProviderButtonStyles(Button activeButton)
    {
        var activeBg = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#27272E"));
        var activeFg = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#FAFAFA"));
        var inactiveFg = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#A1A1AA"));

        foreach (var b in new[] { BtnAiGemini, BtnAiChatGpt, BtnAiClaude })
        {
            if (b == activeButton)
            {
                b.Background = activeBg;
                b.Foreground = activeFg;
            }
            else
            {
                b.Background = Brushes.Transparent;
                b.Foreground = inactiveFg;
            }
        }
    }
}
