using System.Runtime.InteropServices;
using SearchWin.Models;

namespace SearchWin.Services;

internal enum MemoryMode { Normal, Moderado, Intensivo, Crítico }
internal enum SleepAction { None, Suspend, Release }

internal readonly record struct PerformancePolicy(MemoryMode Mode, int SuspendSeconds, int ReleaseMinutes, int MinimizeSeconds = 30)
{
    private static readonly int[] Thresholds = [2048, 1024, 500];

    internal static PerformancePolicy Select(long availableMiB, MemoryMode previous, PerformancePreset preset)
    {
        var limit = SelectPressure(availableMiB, previous);
        // Los plazos personalizados son máximos. Con poca RAM se acortan en segundo plano.
        return limit.Mode == MemoryMode.Normal
            ? new(limit.Mode, preset.SuspendSeconds, preset.ReleaseMinutes, preset.MinimizeSeconds)
            : new(limit.Mode, Math.Min(preset.SuspendSeconds, limit.SuspendSeconds),
                Math.Min(preset.ReleaseMinutes, limit.ReleaseMinutes), preset.MinimizeSeconds);
    }

    internal static PerformancePolicy SelectPressure(long availableMiB, MemoryMode previous)
    {
        int level = 0;
        // Al recuperarse, exigir 128 MiB adicionales para evitar oscilaciones.
        while (level < Thresholds.Length &&
               availableMiB < Thresholds[level] + (level < (int)previous ? 128 : 0))
            level++;

        return (MemoryMode)level switch
        {
            MemoryMode.Crítico => new(MemoryMode.Crítico, 30, 5),
            MemoryMode.Intensivo => new(MemoryMode.Intensivo, 60, 10),
            MemoryMode.Moderado => new(MemoryMode.Moderado, 180, 15),
            _ => new(MemoryMode.Normal, 300, 30)
        };
    }

    internal SleepAction Decide(TimeSpan idle, bool selected, bool minimized, bool suspended)
    {
        if (selected)
            return minimized && !suspended && idle.TotalSeconds >= MinimizeSeconds ? SleepAction.Suspend : SleepAction.None;
        if (idle.TotalMinutes >= ReleaseMinutes) return SleepAction.Release;
        return !suspended && idle.TotalSeconds >= SuspendSeconds ? SleepAction.Suspend : SleepAction.None;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MemoryStatus
    {
        public uint Length, Load;
        public ulong TotalPhysical, AvailablePhysical, TotalPage, AvailablePage, TotalVirtual, AvailableVirtual, Extended;
    }

    [DllImport("kernel32.dll")]
    private static extern bool GlobalMemoryStatusEx(ref MemoryStatus status);

    internal static long? AvailableMiB()
    {
        var status = new MemoryStatus { Length = (uint)Marshal.SizeOf<MemoryStatus>() };
        return GlobalMemoryStatusEx(ref status) ? (long)(status.AvailablePhysical >> 20) : null;
    }
}
