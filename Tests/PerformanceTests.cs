using SearchWin.Services;

namespace SearchWin.Tests;

public class PerformanceTests
{
    [Theory]
    [InlineData(2048, 300, 30)]
    [InlineData(2047, 180, 15)]
    [InlineData(1024, 180, 15)]
    [InlineData(1023, 60, 10)]
    [InlineData(500, 60, 10)]
    [InlineData(499, 30, 5)]
    public void IdleThresholdsFollowPhysicalMemory(long available, int seconds, int minutes)
    {
        var policy = PerformancePolicy.SelectPressure(available, MemoryMode.Normal);
        Assert.Equal(SleepAction.None, policy.Decide(TimeSpan.FromSeconds(seconds - 1), false, false, false));
        Assert.Equal(SleepAction.Suspend, policy.Decide(TimeSpan.FromSeconds(seconds), false, false, false));
        Assert.Equal(SleepAction.None, policy.Decide(TimeSpan.FromSeconds(seconds), false, false, true));
        Assert.Equal(SleepAction.Release, policy.Decide(TimeSpan.FromMinutes(minutes), false, false, true));
    }

    [Fact]
    public void RecoveryRequiresHeadroom()
    {
        Assert.Equal(MemoryMode.Crítico, PerformancePolicy.SelectPressure(627, MemoryMode.Crítico).Mode);
        Assert.Equal(MemoryMode.Intensivo, PerformancePolicy.SelectPressure(628, MemoryMode.Crítico).Mode);
        Assert.Equal(MemoryMode.Normal, PerformancePolicy.SelectPressure(2200, MemoryMode.Crítico).Mode);
    }

    [Fact]
    public void SelectedPanesCanOnlySuspendAfterMinimizeGracePeriod()
    {
        var policy = PerformancePolicy.SelectPressure(100, MemoryMode.Normal);
        Assert.Equal(SleepAction.None, policy.Decide(TimeSpan.FromDays(1), true, false, false));
        Assert.Equal(SleepAction.None, policy.Decide(TimeSpan.FromSeconds(29), true, true, false));
        Assert.Equal(SleepAction.Suspend, policy.Decide(TimeSpan.FromDays(1), true, true, false));
        Assert.Equal(SleepAction.None, policy.Decide(TimeSpan.FromDays(1), true, true, true));
    }

    [Theory]
    [InlineData("blob:https://example.org/123", false)]
    [InlineData("file:///test.html", false)]
    [InlineData("about:blank", false)]
    [InlineData("https://example.org/path", true)]
    public void OnlyWebUrlsAreReleased(string url, bool expected) =>
        Assert.Equal(expected, MainWindow.Restorable(url));

    [Fact]
    public void CpuUsesMachineCapacityAndRejectsInvalidSamples()
    {
        Assert.Equal(12.5, ProcessSampler.Percent(1, 2, 4));
        Assert.Null(ProcessSampler.Percent(-1, 2, 4));
        Assert.Null(ProcessSampler.Percent(1, 0, 4));
    }
}
