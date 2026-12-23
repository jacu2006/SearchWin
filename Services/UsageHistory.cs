namespace SearchWin.Services;

internal readonly record struct UsageSample(DateTime At, double Ram, double? Cpu);

internal sealed class UsageHistory
{
    private readonly Queue<UsageSample> _samples = new();
    internal IReadOnlyCollection<UsageSample> Samples => _samples;

    internal void Add(UsageSample sample)
    {
        while (_samples.TryPeek(out var oldest) &&
               (_samples.Count >= 151 || sample.At - oldest.At > TimeSpan.FromMinutes(5) || sample.At < oldest.At))
            _samples.Dequeue();
        _samples.Enqueue(sample);
    }
}
