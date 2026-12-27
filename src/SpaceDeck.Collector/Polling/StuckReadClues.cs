using System.Diagnostics;
using System.Globalization;

namespace SpaceDeck.Collector.Polling;

/// <summary>
/// For the log line when a stuck hardware read returns: the processors it was seen waiting for, and the programs that used
/// the most processor time meanwhile. The read waits for something that keeps a core; without this nobody can tell what.
/// </summary>
/// <remarks>Costs one quick look a second while a read is late, and two lists of programs per stuck read. One thread at a time.</remarks>
internal sealed class StuckReadClues(TimeProvider time)
{
    /// <summary>A read takes under half a second; looks before this say nothing.</summary>
    private static readonly TimeSpan Late = TimeSpan.FromSeconds(1);

    private const int MostLooks = 12;
    private const int MostPrograms = 3;

    private readonly List<int> _processors = [];
    private PollTrace.Step? _step;
    private Dictionary<(int Id, string Name), (TimeSpan Used, int Priority)>? _before;
    private long _countedFrom;

    /// <summary>About once a second while a read runs.</summary>
    public void Look(PollTrace.Step step, int nativeThreadId) => Look(step, () => ThreadProbe.OnlyProcessor(nativeThreadId));

    internal void Look(PollTrace.Step step, Func<int?> processor)
    {
        if (time.GetElapsedTime(step.Started) < Late)
        {
            return; // also the read after a stuck one, whose clues are taken after this look
        }

        if (!ReferenceEquals(step, _step))
        {
            _step = step;
            _processors.Clear();
        }

        if (_processors.Count < MostLooks && processor() is { } number)
        {
            _processors.Add(number);
        }
    }

    /// <summary>The read counts as stuck now: the programs' processor time is counted from here.</summary>
    public void StartCounting()
    {
        _before = ProcessorTimes();
        _countedFrom = time.GetTimestamp();
    }

    /// <summary>What was found, starting with a space; empty when nothing was.</summary>
    public string Take()
    {
        var text = _processors.Count == 0 ? "" : $" Seen tied to processor {string.Join(", ", _processors)}.";
        if (_before is { } before)
        {
            var seconds = time.GetElapsedTime(_countedFrom).TotalSeconds;
            var busiest = ProcessorTimes()
                .Where(p => before.ContainsKey(p.Key))
                .Select(p => (p.Key.Name, p.Value.Priority, Used: (p.Value.Used - before[p.Key].Used).TotalSeconds))
                .Where(p => p.Used >= 0.1)
                .OrderByDescending(p => p.Used)
                .Take(MostPrograms)
                .Select(p => string.Create(CultureInfo.InvariantCulture, $"{p.Name} {p.Used:0.0} s (priority {p.Priority})"))
                .ToList();
            text += string.Create(CultureInfo.InvariantCulture,
                $" Most processor time in the last {seconds:0.0} s: {(busiest.Count == 0 ? "no program" : string.Join(", ", busiest))}.");
        }

        _processors.Clear();
        _before = null;
        return text;
    }

    private static Dictionary<(int Id, string Name), (TimeSpan Used, int Priority)> ProcessorTimes()
    {
        var times = new Dictionary<(int, string), (TimeSpan, int)>();
        foreach (var process in Process.GetProcesses())
        {
            using (process)
            {
                try
                {
                    if (process.Id != 0) // Windows' idle time
                    {
                        times[(process.Id, process.ProcessName)] = (process.TotalProcessorTime, process.BasePriority);
                    }
                }
                catch (Exception)
                {
                    // Ended meanwhile, or Windows refuses the look at a protected one.
                }
            }
        }

        return times;
    }
}
