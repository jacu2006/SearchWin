using System.Windows;
using System.Windows.Input;
using SearchWin.Models;
using static SearchWin.Services.PageScripts;

namespace SearchWin;

public partial class MainWindow
{
    private void UpdateMiniPlayer()
    {
        // Busca primero una pestaña en segundo plano reproduciendo audio
        BrowserTab? bgPlaying = _session.Spaces
            .SelectMany(s => s.PinnedTabs.Concat(s.Tabs))
            .FirstOrDefault(t => t != _activeTab && t.IsPlayingAudio && t.WebView?.CoreWebView2 != null);

        if (bgPlaying != null)
        {
            _miniPlayerTab = bgPlaying;
        }
        else if (_miniPlayerTab != null &&
                 (_miniPlayerTab == _activeTab || !_miniPlayerTab.IsPausedFromMiniPlayer || _miniPlayerTab.WebView?.CoreWebView2 == null))
        {
            _miniPlayerTab = null;
        }

        if (_miniPlayerTab != null)
        {
            MiniPlayerBorder.Visibility = Visibility.Visible;
            MiniPlayerTitle.Text = _miniPlayerTab.Title;
            BtnMiniPlayPause.Content = _miniPlayerTab.IsPlayingAudio ? "\uE769" : "\uE768";
            BtnMiniMute.Content = _miniPlayerTab.IsMuted ? "\uE74F" : "\uE767";
        }
        else
        {
            MiniPlayerBorder.Visibility = Visibility.Collapsed;
        }
    }

    private async void MiniPlayerTitle_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        var target = _miniPlayerTab;
        if (target == null) return;
        var targetSpace = _session.Spaces.FirstOrDefault(s => s.Id == target.SpaceId);
        if (targetSpace != null && targetSpace != _activeSpace)
            await SwitchSpaceAsync(targetSpace);

        await ActivateTabAsync(target);
    }

    private async void BtnMiniPlayPause_Click(object sender, RoutedEventArgs e)
    {
        if (_miniPlayerTab?.WebView?.CoreWebView2 == null) return;

        string res = await _miniPlayerTab.WebView.CoreWebView2.ExecuteScriptAsync(ToggleMediaPlayPauseScript);
        bool paused = res.Contains("paused", StringComparison.OrdinalIgnoreCase);
        _miniPlayerTab.IsPausedFromMiniPlayer = paused;
        BtnMiniPlayPause.Content = paused ? "\uE768" : "\uE769";
    }

    private async void BtnMiniPip_Click(object sender, RoutedEventArgs e)
    {
        await TogglePictureInPictureAsync(_miniPlayerTab);
    }

    private void BtnMiniMute_Click(object sender, RoutedEventArgs e)
    {
        if (_miniPlayerTab?.WebView?.CoreWebView2 == null) return;

        bool nextMuted = !_miniPlayerTab.WebView.CoreWebView2.IsMuted;
        _miniPlayerTab.WebView.CoreWebView2.IsMuted = nextMuted;
        _miniPlayerTab.IsMuted = nextMuted;
        BtnMiniMute.Content = nextMuted ? "\uE74F" : "\uE767";
    }

    private async Task TogglePictureInPictureAsync(BrowserTab? preferredTab = null)
    {
        var candidates = new List<BrowserTab>();
        if (preferredTab != null) candidates.Add(preferredTab);
        if (_activeTab != null && !candidates.Contains(_activeTab)) candidates.Add(_activeTab);
        if (_miniPlayerTab != null && !candidates.Contains(_miniPlayerTab)) candidates.Add(_miniPlayerTab);

        foreach (var playing in _session.Spaces.SelectMany(s => s.PinnedTabs.Concat(s.Tabs)).Where(t => t.IsPlayingAudio))
        {
            if (!candidates.Contains(playing))
                candidates.Add(playing);
        }

        foreach (var tab in candidates)
        {
            if (tab.IsNewTabPage || tab.WebView?.CoreWebView2 == null) continue;
            string result = await tab.WebView.CoreWebView2.ExecuteScriptAsync(TogglePipScript);
            if (result.Contains("entered", StringComparison.OrdinalIgnoreCase) ||
                result.Contains("exited", StringComparison.OrdinalIgnoreCase))
            {
                return;
            }
        }
    }
}
