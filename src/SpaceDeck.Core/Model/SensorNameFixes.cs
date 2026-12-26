using System.Globalization;

namespace SpaceDeck.Core.Model;

/// <summary>
/// Fixes three kinds of confusing sensor names from LibreHardwareMonitor, within one piece of hardware. Ids, kinds and order
/// never change, so saved names, dashboards and alerts keep working.
/// </summary>
/// <remarks>
/// Seen 2026-12-22 in an AMD tester's report (Ryzen 9 7950X, RTX 4080, Windows Insider 26300):
/// <list type="bullet">
/// <item>The 32 thread loads were named "CPU Core #1" … "CPU Core #32" on a 16-core CPU, with no "Thread #". When a CPU's
/// plain "CPU Core #n" loads are exactly twice its "Core #n" clocks, they are renamed "CPU Core #c Thread #t". Windows
/// numbers the two threads of a core next to each other, so loads 1 and 2 are core 1.</item>
/// <item>Six NVIDIA loads were all named "D3D Copy" (and two "D3D Video Encode"). Sensors of one kind that share a name
/// get " #1", " #2" … in catalog order.</item>
/// <item>AMD cards name how busy their memory is as NVIDIA's name how full theirs is (<see cref="GpuNames.ReadingName"/>).</item>
/// </list>
/// </remarks>
public static class SensorNameFixes
{
    private const string LoadPrefix = "CPU Core #";
    private const string ClockPrefix = "Core #";

    /// <summary>The sensors with fixed names, in the same order (the same list when nothing needed fixing).</summary>
    public static IReadOnlyList<SensorInfo> Apply(IReadOnlyList<SensorInfo> sensors)
    {
        ArgumentNullException.ThrowIfNull(sensors);
        var names = sensors.Select(s => GpuNames.ReadingName(s.Id, s.Kind, s.Name)).ToArray();
        foreach (var group in Enumerable.Range(0, sensors.Count).GroupBy(i => sensors[i].HardwareId, StringComparer.Ordinal))
        {
            var indices = group.ToList();
            NameThreads(sensors, indices, names);
            NumberDuplicates(sensors, indices, names);
        }

        var changed = false;
        var result = new SensorInfo[sensors.Count];
        for (var i = 0; i < sensors.Count; i++)
        {
            if (string.Equals(names[i], sensors[i].Name, StringComparison.Ordinal))
            {
                result[i] = sensors[i];
            }
            else
            {
                result[i] = sensors[i] with { Name = names[i] };
                changed = true;
            }
        }

        return changed ? result : sensors;
    }

    private static void NameThreads(IReadOnlyList<SensorInfo> sensors, List<int> indices, string[] names)
    {
        var loads = new List<(int Index, int Number)>();
        var clocks = 0;
        foreach (var i in indices)
        {
            var sensor = sensors[i];
            if (sensor.Kind == SensorKind.Load && Number(sensor.Name, LoadPrefix) is { } load)
            {
                loads.Add((i, load));
            }
            else if (sensor.Kind == SensorKind.Clock && Number(sensor.Name, ClockPrefix) is not null)
            {
                clocks++;
            }
        }

        // Only the exact pattern: loads numbered 1..2N for N core clocks. Anything else is left alone.
        if (clocks == 0 || loads.Count != 2 * clocks)
        {
            return;
        }

        var numbers = loads.Select(l => l.Number).Order().ToList();
        if (!numbers.SequenceEqual(Enumerable.Range(1, loads.Count)))
        {
            return;
        }

        foreach (var (index, n) in loads)
        {
            var core = (n + 1) / 2;
            var thread = n % 2 == 1 ? 1 : 2;
            names[index] = string.Create(CultureInfo.InvariantCulture, $"{LoadPrefix}{core} Thread #{thread}");
        }
    }

    private static void NumberDuplicates(IReadOnlyList<SensorInfo> sensors, List<int> indices, string[] names)
    {
        foreach (var same in indices.GroupBy(i => (sensors[i].Kind, names[i])).Where(g => g.Count() > 1))
        {
            var k = 0;
            foreach (var i in same)
            {
                names[i] = string.Create(CultureInfo.InvariantCulture, $"{names[i]} #{++k}");
            }
        }
    }

    /// <summary>n for a name that is exactly prefix + digits (so "Core #3 (Effective)" or "Core #3 VID" don't count).</summary>
    private static int? Number(string name, string prefix)
    {
        if (!name.StartsWith(prefix, StringComparison.Ordinal) || name.Length == prefix.Length)
        {
            return null;
        }

        var digits = name.AsSpan(prefix.Length);
        foreach (var c in digits)
        {
            if (!char.IsAsciiDigit(c))
            {
                return null;
            }
        }

        return digits.Length <= 5 && int.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out var n) && n > 0 ? n : null;
    }
}
