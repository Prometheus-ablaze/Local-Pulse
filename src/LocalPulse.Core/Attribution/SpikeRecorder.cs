namespace LocalPulse.Core.Attribution;

/// <summary>
/// Records CPU spikes with the top contributors at the peak ("blame strip", T10).
/// A spike starts when CPU crosses the threshold from below (or on the first
/// observation). While it continues, the mark follows the peak. Null CPU readings
/// are ignored entirely: they neither start nor end a spike.
/// </summary>
public sealed class SpikeRecorder
{
    private readonly double _threshold;
    private readonly int _maxMarks;
    private readonly TimeSpan _retention;
    private readonly List<SpikeMark> _marks = new();
    private double? _previousCpu;
    private bool _inSpike;

    public SpikeRecorder(double threshold = 80, int maxMarks = 50, TimeSpan? retention = null)
    {
        _threshold = threshold;
        _maxMarks = Math.Max(1, maxMarks);
        _retention = retention ?? TimeSpan.FromMinutes(6);
    }

    public void Observe(DateTimeOffset time, double? cpuPercent, IReadOnlyList<AppGroup> groups)
    {
        if (cpuPercent is not { } cpu || double.IsNaN(cpu) || double.IsInfinity(cpu)) return;

        if (cpu >= _threshold)
        {
            bool crossed = _previousCpu is null || _previousCpu < _threshold;
            if (crossed || !_inSpike || _marks.Count == 0)
            {
                _marks.Add(new SpikeMark(time, cpu, TopContributors(groups)));
                _inSpike = true;
            }
            else if (cpu > _marks[^1].Cpu)
            {
                _marks[^1] = new SpikeMark(time, cpu, TopContributors(groups));
            }
        }
        else
        {
            _inSpike = false;
        }
        _previousCpu = cpu;

        var cutoff = time - _retention;
        _marks.RemoveAll(m => m.Time < cutoff);
        if (_marks.Count > _maxMarks) _marks.RemoveRange(0, _marks.Count - _maxMarks);
        if (_marks.Count == 0) _inSpike = false;
    }

    public IReadOnlyList<SpikeMark> Marks => _marks.ToList();

    private static IReadOnlyList<SpikeContributor> TopContributors(IReadOnlyList<AppGroup> groups)
        => (groups ?? Array.Empty<AppGroup>())
            .Where(g => g.CpuPercent is { } c && !double.IsNaN(c) && !double.IsInfinity(c))
            .OrderByDescending(g => g.CpuPercent!.Value)
            .Take(3)
            .Select(g => new SpikeContributor(g.DisplayName, g.CpuPercent!.Value))
            .ToList();
}
