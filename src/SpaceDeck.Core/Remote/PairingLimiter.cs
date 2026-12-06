using System.Net;
using System.Net.Sockets;

namespace SpaceDeck.Core.Remote;

/// <summary>What <see cref="PairingLimiter.TryAttempt"/> decided for one pairing request.</summary>
public enum PairingVerdict
{
    /// <summary>The PIN may be checked (the attempt is already counted as a failure; a success resets everything).</summary>
    Allowed,

    /// <summary>This peer made <see cref="PairingLimiter.FailuresBeforePause"/> wrong guesses: it waits <see cref="PairingLimiter.PeerPause"/>.</summary>
    PeerWaiting,

    /// <summary>This peer has used all its guesses for the current PIN; others can still pair.</summary>
    PeerRefused,

    /// <summary>Too many wrong guesses from several peers: nobody pairs until a new PIN.</summary>
    Locked,
}

/// <summary>
/// The network dashboard's limits on PIN guesses, per PIN (<see cref="Reset"/> when it changes). Every attempt is counted
/// as a failure before the PIN is checked, so parallel requests can't slip past a limit.
/// <list type="bullet">
/// <item>A peer (<see cref="PeerKey"/>: one IPv4 address, one IPv6 /64, all of loopback together) gets
/// <see cref="FailuresBeforePause"/> guesses, then waits <see cref="PeerPause"/>, then gets as many again, then none
/// until a new PIN (<see cref="MaxFailuresPerPeer"/>).</item>
/// <item>All peers together get <see cref="MaxFailures"/> guesses; after that pairing is locked for everyone until a new
/// PIN. That is more than one peer may use, so one peer (another local user, or one device on the network) can't lock
/// out the others however fast it sends; locking needs at least <c>MaxFailures / MaxFailuresPerPeer</c> peers.</item>
/// </list>
/// So a PIN (6 digits, a million choices) can be guessed at most <see cref="MaxFailures"/> times. Thread-safe.
/// </summary>
public sealed class PairingLimiter
{
    /// <summary>Wrong guesses a peer may make before it has to wait.</summary>
    public const int FailuresBeforePause = 5;

    /// <summary>Wrong guesses a peer may make per PIN.</summary>
    public const int MaxFailuresPerPeer = 10;

    /// <summary>Wrong guesses from all peers together per PIN, then pairing is locked until a new PIN.</summary>
    public const int MaxFailures = 50;

    /// <summary>How long a peer waits after <see cref="FailuresBeforePause"/> wrong guesses (a typo-prone person, not a script).</summary>
    public static readonly TimeSpan PeerPause = TimeSpan.FromMinutes(1);

    private readonly TimeProvider _time;
    private readonly Lock _lock = new();
    private readonly Dictionary<string, Peer> _peers = new(StringComparer.Ordinal); // at most MaxFailures entries per PIN
    private int _failures;

    public PairingLimiter(TimeProvider? time = null) => _time = time ?? TimeProvider.System;

    /// <summary>True once all peers together used <see cref="MaxFailures"/> guesses on this PIN.</summary>
    public bool IsLocked
    {
        get
        {
            lock (_lock)
            {
                return _failures >= MaxFailures;
            }
        }
    }

    /// <summary>Decides whether <paramref name="peer"/> (<see cref="PeerKey"/>) may try a PIN now, and if so counts the try.</summary>
    public PairingVerdict TryAttempt(string peer)
    {
        ArgumentNullException.ThrowIfNull(peer);
        lock (_lock)
        {
            if (_failures >= MaxFailures)
            {
                return PairingVerdict.Locked;
            }

            _peers.TryGetValue(peer, out var state);
            if (state is { Failures: >= MaxFailuresPerPeer })
            {
                return PairingVerdict.PeerRefused;
            }

            if (state is { Failures: >= FailuresBeforePause, PausedAt: { } pausedAt } && _time.GetElapsedTime(pausedAt) < PeerPause)
            {
                return PairingVerdict.PeerWaiting;
            }

            state ??= new Peer();
            _peers[peer] = state;
            state.Failures++;
            if (state.Failures == FailuresBeforePause)
            {
                state.PausedAt = _time.GetTimestamp();
            }

            _failures++;
            return PairingVerdict.Allowed;
        }
    }

    /// <summary>A new PIN: earlier guesses say nothing about it, so every count starts over.</summary>
    public void Reset()
    {
        lock (_lock)
        {
            _peers.Clear();
            _failures = 0;
        }
    }

    /// <summary>
    /// The peer a request counts for: an IPv4 address, the /64 network of an IPv6 address (one LAN host owns many), and
    /// every loopback address as one ("127.0.0.2", "127.0.0.3" … are all this PC, so another local user can't pose as
    /// many peers). "?" when the address is unknown.
    /// </summary>
    public static string PeerKey(IPAddress? address)
    {
        if (address is null)
        {
            return "?";
        }

        if (address.IsIPv4MappedToIPv6)
        {
            address = address.MapToIPv4();
        }

        if (IPAddress.IsLoopback(address))
        {
            return "loopback";
        }

        if (address.AddressFamily == AddressFamily.InterNetworkV6)
        {
            return Convert.ToHexString(address.GetAddressBytes(), 0, 8);
        }

        return address.ToString();
    }

    /// <summary>One peer's guesses on this PIN; <see cref="PausedAt"/> is when its pause began. Under the limiter's lock.</summary>
    private sealed class Peer
    {
        public int Failures { get; set; }

        public long? PausedAt { get; set; }
    }
}
