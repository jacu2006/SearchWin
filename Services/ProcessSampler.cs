using System.Diagnostics;
using Microsoft.Web.WebView2.Core;

namespace SearchWin.Services;

internal sealed record ProcessRow(int Pid, string Role, double Ram, double? Cpu);

internal sealed class ProcessSampler
{
    private readonly Dictionary<int, (long Start, long At, double Cpu)> _samples = new();

    internal static double? Percent(double deltaSeconds, double elapsed, int processors) =>
        elapsed <= 0 || deltaSeconds < 0 || processors <= 0 ? null :
        Math.Clamp(100 * deltaSeconds / elapsed / processors, 0, 100);

    internal List<ProcessRow> Read(IEnumerable<CoreWebView2Environment> environments)
    {
        var roles = new Dictionary<int, string> { [Environment.ProcessId] = "SearchWin" };
        foreach (var env in environments)
        {
            try
            {
                foreach (var info in env.GetProcessInfos())
                    roles[info.ProcessId] = info.Kind switch
                    {
                        CoreWebView2ProcessKind.Renderer => "Contenido web",
                        CoreWebView2ProcessKind.Browser => "Motor WebView2",
                        CoreWebView2ProcessKind.Gpu => "GPU",
                        CoreWebView2ProcessKind.Utility => "Servicio auxiliar",
                        _ => info.Kind.ToString()
                    };
            }
            catch (Exception ex) when (ex is InvalidOperationException or System.Runtime.InteropServices.COMException)
            {
                // El último WebView de este perfil puede haberse cerrado.
            }
        }

        var rows = new List<ProcessRow>();
        foreach (var (pid, role) in roles)
        {
            try
            {
                using var process = Process.GetProcessById(pid);
                var start = process.StartTime.Ticks;
                var cpu = process.TotalProcessorTime.TotalSeconds;
                long now = Stopwatch.GetTimestamp();
                double? percent = null;
                if (_samples.TryGetValue(pid, out var last) && last.Start == start)
                    percent = Percent(cpu - last.Cpu, Stopwatch.GetElapsedTime(last.At, now).TotalSeconds, Environment.ProcessorCount);
                _samples[pid] = (start, now, cpu);
                rows.Add(new(pid, role, process.WorkingSet64 / 1048576d, percent));
            }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception)
            {
                // Proceso terminado durante la muestra.
            }
        }
        foreach (var pid in _samples.Keys.Except(roles.Keys).ToArray()) _samples.Remove(pid);
        return rows.OrderByDescending(r => r.Ram).ToList();
    }
}
