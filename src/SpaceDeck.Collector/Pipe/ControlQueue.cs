using SpaceDeck.Core.Protocol;

namespace SpaceDeck.Collector.Pipe;

/// <summary>
/// The control messages one client still has to be sent, in order. Bounded whatever the client does: of the messages that
/// only say how things are now (statuses, the stability logbook, the cooler restart) and of the catalog only the newest
/// waits, so a client that reads slowly can't pile them up in the service. Everything else (hello, history answers, refused
/// requests) is bounded by <see cref="ClientSession"/> and never dropped. Thread-safe.
/// </summary>
internal sealed class ControlQueue
{
    private readonly Lock _lock = new();
    private readonly List<IProtocolMessage> _waiting = [];

    public int Count
    {
        get
        {
            lock (_lock)
            {
                return _waiting.Count;
            }
        }
    }

    public void Enqueue(IProtocolMessage message)
    {
        ArgumentNullException.ThrowIfNull(message);
        lock (_lock)
        {
            for (var i = _waiting.Count - 1; i >= 0; i--)
            {
                if (message is CatalogMessage older && _waiting[i] is CatalogMessage newer && newer.Catalog.Version > older.Catalog.Version)
                {
                    return; // the snapshot at connecting, behind a catalog published meanwhile
                }

                if (Replaces(message, _waiting[i]))
                {
                    _waiting.RemoveAt(i); // the new one goes to the end: what is sent last is what is true now
                }
            }

            _waiting.Add(message);
        }
    }

    public IProtocolMessage? TryTake()
    {
        lock (_lock)
        {
            if (_waiting.Count == 0)
            {
                return null;
            }

            var message = _waiting[0];
            _waiting.RemoveAt(0);
            return message;
        }
    }

    private static bool Replaces(IProtocolMessage message, IProtocolMessage waiting) => (message, waiting) switch
    {
        (CatalogMessage, CatalogMessage) => true,
        (SourceStatusMessage, SourceStatusMessage) => true,
        (StabilityMessage, StabilityMessage) => true,
        (CoolerRestartMessage, CoolerRestartMessage) => true,

        // An error is only replaced by a newer error, and the answer to a refused request (the reason is both its error and
        // its refusal) never: the session counts on it being sent.
        (CollectorStatusMessage n, CollectorStatusMessage w) =>
            w.ConfigError is null || (n.ConfigError is not null && w.ConfigError != w.ChangesRefused),
        _ => false,
    };
}
