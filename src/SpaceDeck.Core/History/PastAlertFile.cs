using System.Text;
using SpaceDeck.Core.Storage;

namespace SpaceDeck.Core.History;

/// <summary>
/// A year of alert events, one line of JSON each, beside alerts.log. The log stays as it is, for people; it has no sensor ids
/// and starts over when it is full. The first use takes over what the log still has, and after a start also what only the log
/// got since: 0.2.3, which somebody may have gone back to for a while, knows no other file. Any thread; never throws for IO problems.
/// </summary>
/// <param name="zone">Whose clock wrote the log.</param>
/// <param name="maxBytes">The oldest events go when the file is larger.</param>
public sealed class PastAlertFile(string path, string logPath, TimeZoneInfo zone, long maxBytes = PastAlertFile.DefaultMaxBytes)
{
    /// <summary>About 15,000 events.</summary>
    public const long DefaultMaxBytes = 4L * 1024 * 1024;

    /// <summary>The file is written anew only when this much of it is too old, not with every read.</summary>
    private const long OldSlackMs = 30 * HistoryReach.DayMs;

    private readonly Lock _lock = new();
    private readonly List<string> _waiting = [];
    private bool _logWasRead;

    public void Append(PastAlertEvent entry)
    {
        lock (_lock)
        {
            var offset = zone.GetUtcOffset(DateTimeOffset.FromUnixTimeMilliseconds(entry.AtUnixMs));
            _waiting.Add(PastAlerts.ToLine(entry with { OffsetMinutes = (int)offset.TotalMinutes }));
            if (_waiting.Count > 1000)
            {
                _waiting.RemoveAt(0); // the folder can't be written: don't grow for good
            }

            Try(WriteWaiting);
        }
    }

    /// <summary>The events of the last year, in the order they were written.</summary>
    public IReadOnlyList<PastAlertEvent> Read(long nowUnixMs)
    {
        lock (_lock)
        {
            Try(WriteWaiting);
            string[] lines = [];
            var isCut = false;
            Try(() => (lines, isCut) = Tail(path));
            var events = lines.Concat(_waiting).Select(PastAlerts.FromLine).OfType<PastAlertEvent>().ToList();
            var oldest = nowUnixMs - HistoryReach.YearMs;
            var kept = events.Where(e => e.AtUnixMs >= oldest).ToList();
            if (isCut || (kept.Count > 0 && events.Exists(e => e.AtUnixMs < oldest - OldSlackMs)))
            {
                Try(() =>
                {
                    SafeJsonFile.WriteAtomic(path, Text(Newest(kept.Select(PastAlerts.ToLine), maxBytes / 4 * 3)));
                    _waiting.Clear();
                });
            }

            return kept;
        }
    }

    private void WriteWaiting()
    {
        if (!File.Exists(path))
        {
            // Before the first event of its own. When the log can't be read now, the events wait for the next time.
            SafeJsonFile.WriteAtomic(path, Text(Newest(FromLog().Select(PastAlerts.ToLine), maxBytes / 4 * 3)));
        }
        else if (!_logWasRead)
        {
            _waiting.InsertRange(0, PastAlerts.After(LastEvent(), FromLog()).Select(PastAlerts.ToLine));
        }

        _logWasRead = true;

        if (_waiting.Count == 0)
        {
            return;
        }

        using var stream = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.Read);
        var text = Text(_waiting);
        if (stream.Length > 0)
        {
            // A crash can cut the last line off: that one is lost, not the next too.
            stream.Seek(-1, SeekOrigin.End);
            text = stream.ReadByte() == '\n' ? text : "\n" + text;
        }

        stream.Write(Encoding.UTF8.GetBytes(text));
        var isTooLong = stream.Length > 2 * maxBytes;
        stream.Dispose();
        _waiting.Clear();
        if (isTooLong)
        {
            // Read does this too, but only when the History page is open.
            SafeJsonFile.WriteAtomic(path, Text(Newest(Tail(path).Lines.Where(l => l.Length > 0), maxBytes / 4 * 3)));
        }
    }

    private IReadOnlyList<PastAlertEvent> FromLog() =>
        PastAlerts.FromLog(new[] { logPath + ".old", logPath }.Where(File.Exists).SelectMany(p => Tail(p).Lines), zone);

    private PastAlertEvent? LastEvent()
    {
        var lines = Tail(path).Lines;
        for (var i = lines.Length - 1; i >= 0; i--)
        {
            if (PastAlerts.FromLine(lines[i]) is { } last)
            {
                return last;
            }
        }

        return null;
    }

    /// <summary>The file's lines, only the newest when it is larger than <c>maxBytes</c>.</summary>
    private (string[] Lines, bool IsCut) Tail(string file)
    {
        using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        var isCut = stream.Length > maxBytes;
        if (isCut)
        {
            stream.Seek(-maxBytes, SeekOrigin.End);
        }

        var bytes = new byte[Math.Min(stream.Length, maxBytes)];
        var read = stream.ReadAtLeast(bytes, bytes.Length, throwOnEndOfStream: false);
        var lines = Encoding.UTF8.GetString(bytes, 0, read).Split('\n').Select(l => l.TrimEnd('\r'));
        return ([.. isCut ? lines.Skip(1) : lines], isCut);
    }

    private static List<string> Newest(IEnumerable<string> lines, long bytes)
    {
        var all = lines.ToList();
        var first = all.Count;
        while (first > 0 && (bytes -= Encoding.UTF8.GetByteCount(all[first - 1]) + 1) >= 0)
        {
            first--;
        }

        return all[first..];
    }

    private static string Text(IReadOnlyCollection<string> lines) => lines.Count == 0 ? "" : string.Join('\n', lines) + "\n";

    private static void Try(Action action)
    {
        try
        {
            action();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Like the log: optional.
        }
    }
}
