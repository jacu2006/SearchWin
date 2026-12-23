namespace SearchWin.Models;

public sealed record PerformancePreset(int MinimizeSeconds, int SuspendSeconds, int ReleaseMinutes, int SyncMinutes)
{
    internal static PerformancePreset Default(string name) => name switch
    {
        "Eco" => new(5, 30, 5, 10),
        "Rendimiento" => new(120, 600, 60, 1),
        _ => new(30, 180, 15, 5)
    };

    internal bool Valid => MinimizeSeconds is >= 1 and <= 3600 && SuspendSeconds is >= 5 and <= 86400 &&
        ReleaseMinutes is >= 1 and <= 1440 && ReleaseMinutes * 60 > SuspendSeconds &&
        SyncMinutes is >= 1 and <= 60;
}
