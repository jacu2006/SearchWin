using System.Windows;
using System.Windows.Threading;
using System.Windows.Media;
using SearchWin.Models;
using SearchWin.Services;

namespace SearchWin;

internal sealed record TabRow(BrowserTab Tab, string Space, string Title, string State, string Idle, string Diagnostic);

public partial class TaskManagerWindow : Window
{
    private readonly UsageHistory _history = new();
    private readonly MainWindow _browser;
    private readonly ProcessSampler _sampler = new();
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(2) };

    internal TaskManagerWindow(MainWindow browser)
    {
        InitializeComponent();
        Owner = _browser = browser;
        _timer.Tick += (_, _) => Refresh();
        Closed += (_, _) => _timer.Stop();
        Loaded += (_, _) => Refresh();
        _timer.Start();
    }

    private void Refresh()
    {
        if (WindowState == WindowState.Minimized || _browser.WindowState == WindowState.Minimized || !IsVisible) return;
        var selected = (Tabs.SelectedItem as TabRow)?.Tab;
        var tabs = _browser.ReadTabs().ToList();
        Tabs.ItemsSource = tabs;
        Tabs.SelectedItem = tabs.Find(t => t.Tab == selected);
        var processes = _browser.ReadProcesses(_sampler);
        Processes.ItemsSource = processes;
        var cpu = processes.Any(p => p.Cpu.HasValue) ? $"{processes.Sum(p => p.Cpu):N2} %" : "—";
        Summary.Text = $"{tabs.Count} pestañas   ·   {processes.Count} procesos   ·   {processes.Sum(p => p.Ram):N0} MiB   ·   CPU {cpu}";
        var usage = new UsageSample(DateTime.UtcNow, processes.Sum(p => p.Ram),
            processes.Any(p => p.Cpu.HasValue) ? processes.Sum(p => p.Cpu) : null);
        _history.Add(usage);
        DrawHistory(usage.At);
        var policy = _browser.Policy;
        Mode.Text = $"{_browser.ProfileName}   ·   Presión {policy.Mode}   ·   {PerformancePolicy.AvailableMiB():N0} MiB disponibles   ·   Suspensión en {policy.SuspendSeconds} s   ·   Liberación en {policy.ReleaseMinutes} min";
    }

    private void DrawHistory(DateTime now)
    {
        var samples = _history.Samples;
        double maxRam = samples.Max(s => s.Ram);
        double? maxCpu = samples.Max(s => s.Cpu);
        RamHistory.Text = $"RAM · 5 min     Máx. {maxRam:N0} MiB";
        CpuHistory.Text = maxCpu == null ? "CPU · Tomando muestras…" : $"CPU · 5 min     Máx. {maxCpu:N2} %";
        Point Plot(UsageSample s, double value, double max) =>
            new(299 - (now - s.At).TotalSeconds * 298 / 300, 42 - 40 * value / Math.Max(0.01, max));
        RamGraph.Points = new PointCollection(samples.Select(s => Plot(s, s.Ram, maxRam)));
        CpuGraph.Points = new PointCollection(samples.Where(s => s.Cpu != null)
            .Select(s => Plot(s, s.Cpu.GetValueOrDefault(), maxCpu.GetValueOrDefault())));
    }

    private async void Run(SleepAction action)
    {
        if (Tabs.SelectedItem is not TabRow row)
        {
            Feedback.Text = "Selecciona una pestaña.";
            return;
        }
        Actions.IsEnabled = false;
        try
        {
            var ok = await _browser.ManageTabAsync(row.Tab, action);
            if (!IsVisible) return;
            if (ok && action == SleepAction.None) { Close(); return; }
            Feedback.Text = ok ? "Acción completada." : "No se pudo aplicar a esta pestaña. " + _browser.TabDiagnostic(row.Tab) + ".";
            Refresh();
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine(ex);
            Feedback.Text = "La acción no se pudo completar.";
        }
        finally { Actions.IsEnabled = true; }
    }

    private void Open_Click(object sender, RoutedEventArgs e) => Run(SleepAction.None);
    private void Suspend_Click(object sender, RoutedEventArgs e) => Run(SleepAction.Suspend);
    private void Release_Click(object sender, RoutedEventArgs e) => Run(SleepAction.Release);
}
