using System.Windows;
using SearchWin.Models;
using SearchWin.Services;

namespace SearchWin;

public partial class MainWindow
{
    private TaskManagerWindow? _taskManager;

    private void ShowTasks_Click(object sender, RoutedEventArgs e) => ShowTasks();

    private void ShowTasks()
    {
        if (_taskManager == null)
        {
            _taskManager = new TaskManagerWindow(this);
            _taskManager.Closed += (_, _) => _taskManager = null;
            _taskManager.Show();
        }
        if (_taskManager.WindowState == WindowState.Minimized) _taskManager.WindowState = WindowState.Normal;
        _taskManager.Activate();
    }

    internal List<ProcessRow> ReadProcesses(ProcessSampler sampler) => sampler.Read(_profiles.Ready);
    internal PerformancePolicy Policy => _policy;

    internal IEnumerable<TabRow> ReadTabs()
    {
        foreach (var space in _session.Spaces)
        foreach (var tab in space.PinnedTabs.Concat(space.Tabs))
        {
            var state = tab.IsNewTabPage ? "Nueva" : tab.WebView == null ? (tab.RestoreScroll != null ? "Hibernada" : "Sin cargar") :
                tab.IsSuspended ? "Suspendida" : tab.IsPlayingAudio ? "Audio" :
                tab == _activeTab ? "Activa" : tab == _splitTab ? "Dividida" : "En segundo plano";
            var idle = Selected(tab) ? "—" : $"{Math.Max(0, (int)(DateTime.UtcNow - tab.LastActiveUtc).TotalMinutes)} min";
            yield return new(tab, space.Name, tab.Title, state, idle, TabDiagnostic(tab));
        }
    }

    internal async Task<bool> ManageTabAsync(BrowserTab tab, SleepAction action)
    {
        if (_closing || !AllBrowserTabs().Contains(tab)) return false;
        if (action != SleepAction.None) return await ReduceTabAsync(tab, action);
        var space = _session.Spaces.First(s => s.Id == tab.SpaceId);
        if (space != _activeSpace)
        {
            space.LastActiveTab = tab;
            await SwitchSpaceAsync(space);
        }
        else await ActivateTabAsync(tab);
        Activate();
        return true;
    }
}
