using System.Text.Json;
using SearchWin.Models;
using SearchWin.Services;

namespace SearchWin.Tests;

public class PerformanceProfileTests
{
    [Theory]
    [InlineData("Eco", 5, 30, 5, 10)]
    [InlineData("Equilibrado", 30, 180, 15, 5)]
    [InlineData("Rendimiento", 120, 600, 60, 1)]
    public void DefaultsApplyWithoutMemoryPressure(string name, int minimize, int suspend, int release, int sync)
    {
        var settings = new AppSettings { PerformanceProfile = name };
        Assert.Equal(new PerformancePreset(minimize, suspend, release, sync), settings.Preset);
        var policy = PerformancePolicy.Select(4096, MemoryMode.Normal, settings.Preset);
        Assert.Equal(SleepAction.None, policy.Decide(TimeSpan.FromSeconds(minimize - 1), true, true, false));
        Assert.Equal(SleepAction.Suspend, policy.Decide(TimeSpan.FromSeconds(minimize), true, true, false));
        Assert.Equal(SleepAction.Suspend, policy.Decide(TimeSpan.FromSeconds(suspend), false, false, false));
        Assert.Equal(SleepAction.Release, policy.Decide(TimeSpan.FromMinutes(release), false, false, true));
    }

    [Fact]
    public void ProfilesPersistIndependentlyAndSnapshotsAreStable()
    {
        var settings = JsonSerializer.Deserialize<AppSettings>("{}")!;
        Assert.Equal("Equilibrado", settings.ProfileName);
        settings.Preset = new(12, 90, 8, 3);
        var snapshot = settings.Snapshot();
        settings.PerformanceProfile = "Eco";
        settings.Preset = new(2, 10, 1, 6);
        var restored = JsonSerializer.Deserialize<AppSettings>(JsonSerializer.Serialize(settings))!;
        Assert.Equal(new PerformancePreset(2, 10, 1, 6), restored.Preset);
        restored.PerformanceProfile = "Equilibrado";
        Assert.Equal(snapshot.Preset, restored.Preset);
        Assert.Null(snapshot.Eco);
    }

    [Fact]
    public void InvalidLocalSettingsFallBackToBalanced()
    {
        var settings = new AppSettings { PerformanceProfile = "unknown", Balanced = new(0, 0, 0, 0) };
        Assert.Equal("Equilibrado", settings.ProfileName);
        Assert.Equal(PerformancePreset.Default("Equilibrado"), settings.Preset);
    }

    [Theory]
    [InlineData(0, 10, 1, 1)]
    [InlineData(5, 4, 1, 1)]
    [InlineData(5, 60, 1, 1)]
    [InlineData(5, 10, 1441, 1)]
    [InlineData(5, 10, 1, 61)]
    public void InvalidIntervalsAreRejected(int minimize, int suspend, int release, int sync)
    {
        var settings = new AppSettings();
        Assert.Throws<ArgumentOutOfRangeException>(() => settings.Preset = new(minimize, suspend, release, sync));
    }

    [Fact]
    public void PressureOnlyShortensInactiveDeadlines()
    {
        var performance = PerformancePreset.Default("Rendimiento");
        var critical = PerformancePolicy.Select(250, MemoryMode.Normal, performance);
        Assert.Equal(new PerformancePolicy(MemoryMode.Crítico, 30, 5, 120), critical);
        var custom = PerformancePolicy.Select(250, MemoryMode.Normal, new(3, 15, 2, 5));
        Assert.Equal(new PerformancePolicy(MemoryMode.Crítico, 15, 2, 3), custom);
    }

    [Fact]
    public void HistoryIsBoundedAndExpiresAfterFiveMinutes()
    {
        var history = new UsageHistory();
        var start = DateTime.UtcNow;
        for (int i = 0; i < 200; i++) history.Add(new(start.AddSeconds(i), i, null));
        Assert.Equal(151, history.Samples.Count);
        history.Add(new(start.AddMinutes(10), 30, 2));
        Assert.Single(history.Samples);
    }

    [Theory]
    [InlineData(-1, "Formulario editado")]
    [InlineData(-2, "Vídeo flotante")]
    [InlineData(-3, "Pantalla completa")]
    [InlineData(-4, "Multimedia activa")]
    [InlineData(-5, "Marco sin verificar")]
    [InlineData(0, null)]
    public void DetectsProtectionReasons(int value, string? expected) =>
        Assert.Equal(expected, PageActivity.Describe(value));
}
