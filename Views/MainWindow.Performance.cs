using System.Windows;
using System.Windows.Threading;
using SearchWin.Helpers;
using SearchWin.Models;
using SearchWin.Services;

namespace SearchWin;

public partial class MainWindow
{
    private PerformancePolicy _policy = PerformancePolicy.Select(long.MaxValue, MemoryMode.Normal, PerformancePreset.Default("Equilibrado"));
    private readonly DispatcherTimer _minimizeTimer = new();
    private bool _ecoActive;
    internal string ProfileName => _appSettings.ProfileName;
    private DateTime? _minimizedAt;
    private readonly HashSet<BrowserTab> _sleepPending = new();
    private PageActivity? _aiActivity;

    private IEnumerable<BrowserTab> AllBrowserTabs() =>
        _session.Spaces.SelectMany(s => s.PinnedTabs.Concat(s.Tabs));

    private bool Selected(BrowserTab tab) => tab == _activeTab || tab == _splitTab;

    private void UpdatePerformanceMode()
    {
        var preset = _appSettings.Preset;
        _policy = PerformancePolicy.Select(PerformancePolicy.AvailableMiB() ?? long.MaxValue, _policy.Mode, preset);
        var interval = TimeSpan.FromMinutes(_minimizedAt != null ? preset.SyncMinutes :
            _policy.Mode >= MemoryMode.Intensivo ? 2 : 1);
        if (_autoSyncTimer.Interval != interval) _autoSyncTimer.Interval = interval;

        if (_minimizedAt is { } since && !_closing)
        {
            var delay = since.AddSeconds(_policy.MinimizeSeconds) - DateTime.UtcNow;
            if (delay > TimeSpan.Zero)
            {
                _minimizeTimer.Interval = delay;
                _minimizeTimer.Start();
            }
        }
    }

    private async void MinimizeTimer_Tick(object? sender, EventArgs e)
    {
        _minimizeTimer.Stop();
        if (_closing || _minimizedAt == null) return;
        // Independiente del barrido periódico para respetar incluso el plazo de 5 s.
        await ObserveAsync(SuspendMinimizedAsync(), "Ahorro al minimizar");
    }

    private async Task SuspendMinimizedAsync()
    {
        if (_minimizedAt is not { } start) return;
        if ((DateTime.UtcNow - start).TotalSeconds < _policy.MinimizeSeconds)
        {
            UpdatePerformanceMode();
            return;
        }
        foreach (var tab in AllBrowserTabs().Where(Selected).ToList())
        {
            if (_minimizedAt != start || _closing) return;
            if (Selected(tab) && !tab.IsSuspended)
                await ReduceTabAsync(tab, SleepAction.Suspend, true);
        }
    }

    private static void ResumeTab(BrowserTab tab)
    {
        if (tab.WebView?.CoreWebView2 is not { } core) return;
        if (core.IsSuspended) core.Resume();
        tab.IsSuspended = false;
        tab.IdleScroll = null;
        tab.SleepDiagnostic = null;
    }

    private void HandleWindowVisibility()
    {
        if (_closing) return;
        if (WindowState == WindowState.Minimized && _minimizedAt == null)
        {
            _minimizedAt = DateTime.UtcNow;
            RootGrid.Visibility = Visibility.Hidden;
            _ecoActive = EnergyEfficiency.SetEcoQoS(true);
        }
        else if (WindowState != WindowState.Minimized && _minimizedAt != null)
        {
            _minimizedAt = null;
            _minimizeTimer.Stop();
            if (_ecoActive) EnergyEfficiency.SetEcoQoS(false);
            _ecoActive = false;
            RootGrid.Visibility = Visibility.Visible;
            foreach (var tab in AllBrowserTabs().Where(Selected))
            {
                if (tab.WebView is not { } view || tab.IsNewTabPage) continue;
                ResumeTab(tab);
                view.Visibility = Visibility.Visible;
            }
            if (_aiPanelVisible && _aiWebView?.CoreWebView2?.IsSuspended == true)
                _aiWebView.CoreWebView2.Resume();
        }
        UpdatePerformanceMode();
    }

    private async Task HibernateInactiveTabsAsync()
    {
        UpdatePerformanceMode();
        foreach (var tab in AllBrowserTabs().OrderBy(t => t.LastActiveUtc).ToList())
        {
            if (_closing) return;
            if (tab.WebView == null || tab.IsNewTabPage) continue;
            bool selected = Selected(tab);
            var since = selected ? _minimizedAt : tab.LastActiveUtc;
            if (since == null) continue;
            var action = _policy.Decide(DateTime.UtcNow - since.Value, selected, _minimizedAt != null, tab.IsSuspended);
            if (action == SleepAction.Release && ReleaseBlock(tab) != null)
                action = tab.IsSuspended ? SleepAction.None : SleepAction.Suspend;
            if (action != SleepAction.None)
            {
                await ReduceTabAsync(tab, action, selected);
                // Dejar pasar los eventos de teclado y ratón entre liberaciones consecutivas.
                if (action == SleepAction.Release) await Dispatcher.Yield(DispatcherPriority.Background);
            }
        }

        bool AiHidden() => !_aiPanelVisible || (_minimizedAt is { } since &&
            (DateTime.UtcNow - since).TotalSeconds >= _policy.MinimizeSeconds);
        if (AiHidden() && _aiActivity is { Busy: false } activity &&
            _aiWebView?.CoreWebView2 is { IsSuspended: false, IsDocumentPlayingAudio: false } core)
        {
            var revision = activity.Revision;
            if (await activity.GetIdleScrollAsync(core) == null || _closing || !AiHidden() ||
                activity.Revision != revision || core.IsDocumentPlayingAudio) return;
            if (await core.TrySuspendAsync() && !_closing && !AiHidden()) core.Resume();
        }
    }

    private string? ActivityBlock(BrowserTab tab)
    {
        if (tab.WebView?.CoreWebView2 is not { } core || tab.Activity == null ||
            tab.Initialization is { IsCompleted: false }) return "Inicializando";
        if (tab.IsPlayingAudio || core.IsDocumentPlayingAudio) return "Audio activo";
        if (tab.IsPausedFromMiniPlayer) return "Minirreproductor";
        if (core.ContainsFullScreenElement) return "Pantalla completa";
        if (_downloads.Items.Any(d => d.TabId == tab.Id && d.IsInProgress)) return "Descarga activa";
        return tab.Activity.Protection;
    }

    private static string? ReleaseBlock(BrowserTab tab)
    {
        if (tab.Activity is not { CanReload: true }) return "Solicitud no repetible";
        if (!Restorable(tab.Url) || tab.WebView?.CoreWebView2 is not { } core ||
            !Uri.TryCreate(core.Source, UriKind.Absolute, out var source) || source.AbsoluteUri != new Uri(tab.Url).AbsoluteUri)
            return "URL no recargable";
        if (tab.IsSuspended && (tab.IdleScroll == null || tab.IdleRevision != tab.Activity.Revision))
            return "Contenido modificado";
        return null;
    }

    internal string TabDiagnostic(BrowserTab tab)
    {
        if (tab.WebView == null) return tab.RestoreScroll != null ? "Recarga al abrir" : tab.IsSuspended ? "Carga al abrir" : "—";
        if (Selected(tab) && _minimizedAt == null) return "Visible";
        if (_sleepPending.Contains(tab)) return "Comprobando";
        return ActivityBlock(tab) ?? tab.SleepDiagnostic ?? (tab.IsSuspended ? ReleaseBlock(tab) ?? "En pausa" : "En espera");
    }

    private async Task<bool> ReduceTabAsync(BrowserTab tab, SleepAction action, bool allowMinimized = false)
    {
        var view = tab.WebView;
        if (_closing || view?.CoreWebView2 is not { } core || tab.Activity is not { } activity ||
            tab.Initialization is { IsCompleted: false } || !_sleepPending.Add(tab)) return false;

        var revision = activity.Revision;
        var lastActive = tab.LastActiveUtc;
        var minimized = _minimizedAt;
        bool Safe() => !_closing && tab.WebView == view && tab.LastActiveUtc == lastActive &&
            (!Selected(tab) || (allowMinimized && minimized != null && minimized == _minimizedAt &&
             action == SleepAction.Suspend)) &&
            activity.Revision == revision && ActivityBlock(tab) == null &&
            (action != SleepAction.Release || ReleaseBlock(tab) == null);

        try
        {
            tab.SleepDiagnostic = action == SleepAction.Release ? ReleaseBlock(tab) : null;
            if (!Safe()) return false;

            if (!core.IsSuspended)
            {
                tab.IsSuspended = false;
                var scroll = await activity.GetIdleScrollAsync(core);
                if (!Safe()) return false;
                if (scroll == null)
                {
                    tab.SleepDiagnostic = activity.LastReason;
                    return false;
                }
                view.Visibility = Visibility.Collapsed;
                bool suspended = await core.TrySuspendAsync();
                if (!Safe()) return false;
                if (!suspended)
                {
                    tab.SleepDiagnostic = "WebView2 ocupado";
                    return false;
                }
                tab.IdleScroll = scroll;
                tab.IdleRevision = revision;
                tab.IsSuspended = true;
            }

            if (action == SleepAction.Release && tab.IdleScroll != null && tab.IdleRevision == revision)
            {
                tab.RestoreScroll = (tab.Url, tab.IdleScroll.Value);
                ReleaseView(tab);
                return true;
            }
            return action == SleepAction.Suspend && tab.IsSuspended;
        }
        catch (Exception ex)
        {
            if (tab.WebView == view && !Selected(tab)) tab.SleepDiagnostic = "Comprobación fallida";
            System.Diagnostics.Debug.WriteLine(ex.Message);
            return false;
        }
        finally
        {
            _sleepPending.Remove(tab);
            if (!_closing && tab.WebView == view && !tab.IsSuspended)
            {
                if (Selected(tab)) view.Visibility = Visibility.Visible;
                if (core.IsSuspended) core.Resume();
            }
        }
    }

    internal static bool Restorable(string url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https";
}
