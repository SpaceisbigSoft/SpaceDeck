using System.Diagnostics;
using SpaceDeck.Collector.Stability;
using SpaceDeck.Core.Stability;

namespace SpaceDeck.Collector.Tests;

/// <summary>The crash recorder as it really ends: in the middle of its work, with nobody closing the file.</summary>
public sealed class CrashRingKilledTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("spacedeck-ring-").FullName;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    [Fact]
    public void AfterASuddenEnd_TheReadingsUpToTheLastSecondsAreThere()
    {
        TestChild.ShareRuntime();
        var start = new ProcessStartInfo(TestChild.ExePath) { CreateNoWindow = true };
        start.ArgumentList.Add(TestChild.CrashRingArgument);
        start.ArgumentList.Add(_dir);
        var current = Path.Combine(_dir, "current.sdr");
        int seen;
        using (var child = Process.Start(start)!)
        {
            try
            {
                // Two of the recorder's own flushes, which are two seconds apart: once the first is over, more must follow.
                int first, again = WaitForMoreThan(0);
                do
                {
                    first = again;
                    Thread.Sleep(300);
                    again = Read(current).Rows.Count;
                }
                while (again > first);

                seen = WaitForMoreThan(first);
            }
            finally
            {
                child.Kill();
                child.WaitForExit();
            }
        }

        using var next = new CrashRingRecorder(_dir, startTimer: false);
        var rows = Read(Assert.Single(next.LastRunFiles)).Rows;
        Assert.InRange(rows.Count, seen, CrashRingRecorder.Slots);
        Assert.Equal(Enumerable.Range(0, rows.Count).Select(i => TestChild.RingStart + (i * 1000L)), rows.Select(r => r.TimeUnixMs));
        Assert.Equal(Enumerable.Range(0, rows.Count).Select(i => (float)i), rows.Select(r => r.Values[0]));

        int WaitForMoreThan(int rows)
        {
            var found = 0;
            Assert.True(SpinWait.SpinUntil(() =>
            {
                Thread.Sleep(20);
                try
                {
                    return File.Exists(current) && (found = Read(current).Rows.Count) > rows;
                }
                catch (InvalidDataException)
                {
                    return false; // the header is being written
                }
            }, TimeSpan.FromSeconds(30)));
            return found;
        }
    }

    private static CrashRingData Read(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        return CrashRing.Read(stream);
    }
}
