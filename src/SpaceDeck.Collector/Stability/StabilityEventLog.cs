using System.Diagnostics.Eventing.Reader;

namespace SpaceDeck.Collector.Stability;

/// <summary>One System log event: its XML and, when asked for, its message.</summary>
internal readonly record struct RawEvent(string Xml, string? Description);

/// <summary>Reading the Windows System log (tests pass a fake). Calls may block for a while: never on the poll thread.</summary>
internal interface IStabilityEventLog : IDisposable
{
    /// <summary>Events matching an XPath query, newest first, at most <paramref name="max"/>.</summary>
    /// <param name="withDescription">Also format each event's message (slower; WHEA events only).</param>
    IReadOnlyList<RawEvent> Query(string xpath, int max, bool withDescription);

    /// <summary>When the oldest event still in the System log was written, or null when it's empty.</summary>
    long? OldestEventUnixMs();

    /// <summary>Calls <paramref name="onEvent"/> for each new event matching the query (on a thread pool thread). A watch
    /// started before ends; after <paramref name="onError"/> the watch may have ended and has to be started again.</summary>
    void Watch(string xpath, Action<RawEvent> onEvent, Action<Exception> onError);
}

/// <summary>The System log through <c>System.Diagnostics.Eventing.Reader</c>. LocalSystem may read it.</summary>
internal sealed class WindowsStabilityEventLog : IStabilityEventLog
{
    private const string LogName = "System";
    private volatile EventLogWatcher? _watcher;

    public IReadOnlyList<RawEvent> Query(string xpath, int max, bool withDescription)
    {
        var query = new EventLogQuery(LogName, PathType.LogName, xpath) { ReverseDirection = true };
        using var reader = new EventLogReader(query);
        var events = new List<RawEvent>();
        while (events.Count < max)
        {
            using var record = reader.ReadEvent();
            if (record is null)
            {
                break;
            }

            events.Add(new RawEvent(record.ToXml(), withDescription ? Describe(record) : null));
        }

        return events;
    }

    public long? OldestEventUnixMs()
    {
        using var reader = new EventLogReader(new EventLogQuery(LogName, PathType.LogName, "*"));
        using var record = reader.ReadEvent();
        return record?.TimeCreated is { } time ? new DateTimeOffset(time).ToUnixTimeMilliseconds() : null;
    }

    public void Watch(string xpath, Action<RawEvent> onEvent, Action<Exception> onError)
    {
        ArgumentNullException.ThrowIfNull(onEvent);
        ArgumentNullException.ThrowIfNull(onError);
        Dispose();
        var watcher = new EventLogWatcher(new EventLogQuery(LogName, PathType.LogName, xpath));
        watcher.EventRecordWritten += (_, e) =>
        {
            // Runs on a thread pool thread: anything escaping would end the service.
            try
            {
                if (_watcher != watcher)
                {
                    return; // ended by us, which Windows reports as "canceled"
                }

                if (e.EventException is { } problem)
                {
                    onError(problem);
                    return;
                }

                using var record = e.EventRecord;
                if (record is not null)
                {
                    onEvent(new RawEvent(record.ToXml(), Describe(record)));
                }
            }
            catch (Exception ex)
            {
                onError(ex);
            }
        };

        _watcher = watcher;
        try
        {
            watcher.Enabled = true;
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    public void Dispose()
    {
        var watcher = _watcher;
        _watcher = null;
        watcher?.Dispose();
    }

    /// <summary>The event's message; null when its provider's message file can't be loaded.</summary>
    private static string? Describe(EventRecord record)
    {
        try
        {
            return record.FormatDescription();
        }
        catch (EventLogException)
        {
            return null;
        }
    }
}
