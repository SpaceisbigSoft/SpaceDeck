namespace SpaceDeck.Core.Storage;

/// <summary>
/// Something kept in a file until the background service has it (a restored backup's collector settings): it may go only
/// after it was sent and the service has reported since. A lost connection means sending it again on the next one.
/// Thread-safe: reports come on the connection's thread, also while the sending is under way.
/// </summary>
public sealed class PendingDelivery
{
    private readonly Lock _gate = new();
    private int _connection;
    private State _state;

    private enum State
    {
        None,
        Sending,

        /// <summary>The service reported while the sending was under way.</summary>
        SendingAndReported,
        Sent,
    }

    /// <summary>A new connection: nothing has been sent on it. Returns its number for the calls below.</summary>
    public int Connected()
    {
        lock (_gate)
        {
            _state = State.None;
            return ++_connection;
        }
    }

    /// <summary>The connection there is now.</summary>
    public int Connection
    {
        get
        {
            lock (_gate)
            {
                return _connection;
            }
        }
    }

    /// <summary>Sending begins. False when that connection is over: don't send.</summary>
    public bool Begin(int connection)
    {
        lock (_gate)
        {
            if (connection != _connection)
            {
                return false;
            }

            _state = State.Sending;
            return true;
        }
    }

    /// <summary>It was sent, or that failed. True when it has arrived: the file can go.</summary>
    public bool End(int connection, bool isSent)
    {
        lock (_gate)
        {
            if (connection != _connection)
            {
                return false;
            }

            var hasArrived = isSent && _state == State.SendingAndReported;
            _state = isSent && !hasArrived ? State.Sent : State.None;
            return hasArrived;
        }
    }

    /// <summary>The service reported its state. True when what was sent before has arrived: the file can go.</summary>
    public bool Reported()
    {
        lock (_gate)
        {
            var hasArrived = _state == State.Sent;
            _state = _state switch
            {
                State.Sending => State.SendingAndReported,
                State.Sent => State.None,
                var other => other,
            };
            return hasArrived;
        }
    }
}
