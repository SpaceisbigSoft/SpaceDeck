using System.Net;
using SpaceDeck.Core.Remote;

namespace SpaceDeck.Core.Tests;

public class RemoteTests
{
    [Fact]
    public void Tokens_AreRandom_Base64Url_AndHashedToLowerHex()
    {
        var a = RemoteTokens.New();
        var b = RemoteTokens.New();
        Assert.NotEqual(a, b);
        Assert.Equal(43, a.Length);
        Assert.All(a, c => Assert.True(char.IsAsciiLetterOrDigit(c) || c is '-' or '_'));

        // SHA-256("abc"), the FIPS 180-2 example.
        Assert.Equal("ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad", RemoteTokens.Hash("abc"));
        Assert.True(RemoteTokens.IsHash(RemoteTokens.Hash(a)));
        Assert.NotEqual(RemoteTokens.Hash(a), RemoteTokens.Hash(b));
    }

    [Theory]
    [InlineData(null, false)]
    [InlineData("", false)]
    [InlineData("ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad", true)]
    [InlineData("BA7816BF8F01CFEA414140DE5DAE2223B00361A396177A9CB410FF61F20015AD", false)] // not what Hash writes
    [InlineData("ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015a", false)] // 63 digits
    [InlineData("za7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad", false)]
    public void IsHash_AcceptsOnlyWhatHashWrites(string? value, bool expected) =>
        Assert.Equal(expected, RemoteTokens.IsHash(value));

    [Fact]
    public void HashesEqual_ComparesWholeHashes()
    {
        var hash = RemoteTokens.Hash("token");
        Assert.True(RemoteTokens.HashesEqual(RemoteTokens.Hash("token"), hash));
        Assert.False(RemoteTokens.HashesEqual(RemoteTokens.Hash("token2"), hash));
        Assert.False(RemoteTokens.HashesEqual(hash[..10], hash));
    }

    [Fact]
    public void StoredHash_KeepsAHash_HashesAnOldPlainToken_AndDropsARecordWithNeither()
    {
        var hash = RemoteTokens.Hash("old-token");

        Assert.Equal(hash, RemoteTokens.StoredHash(hash, null));
        Assert.Equal(hash, RemoteTokens.StoredHash(hash, "something else")); // an existing hash wins
        Assert.Equal(hash, RemoteTokens.StoredHash(null, "old-token")); // settings from before hashing: still paired
        Assert.Equal(hash, RemoteTokens.StoredHash("", "old-token"));
        Assert.Null(RemoteTokens.StoredHash(null, null));
        Assert.Null(RemoteTokens.StoredHash("not a hash", ""));
    }

    [Fact]
    public void Pairing_APeerWaitsAfterFiveGuesses_ThenGetsFiveMore_ThenNoneUntilANewPin()
    {
        var clock = new ManualClock();
        var limiter = new PairingLimiter(clock);
        for (var i = 0; i < PairingLimiter.FailuresBeforePause; i++)
        {
            Assert.Equal(PairingVerdict.Allowed, limiter.TryAttempt("10.0.0.5"));
        }

        Assert.Equal(PairingVerdict.PeerWaiting, limiter.TryAttempt("10.0.0.5"));
        clock.Advance(PairingLimiter.PeerPause - TimeSpan.FromSeconds(1));
        Assert.Equal(PairingVerdict.PeerWaiting, limiter.TryAttempt("10.0.0.5"));
        clock.Advance(TimeSpan.FromSeconds(1));
        for (var i = PairingLimiter.FailuresBeforePause; i < PairingLimiter.MaxFailuresPerPeer; i++)
        {
            Assert.Equal(PairingVerdict.Allowed, limiter.TryAttempt("10.0.0.5"));
        }

        clock.Advance(TimeSpan.FromHours(1));
        Assert.Equal(PairingVerdict.PeerRefused, limiter.TryAttempt("10.0.0.5"));
        Assert.Equal(PairingVerdict.Allowed, limiter.TryAttempt("10.0.0.6")); // others aren't affected
        Assert.False(limiter.IsLocked);

        limiter.Reset(); // a new PIN
        Assert.Equal(PairingVerdict.Allowed, limiter.TryAttempt("10.0.0.5"));
    }

    [Fact]
    public void Pairing_OnePeerCantLockOutOthers_HoweverFastItSends()
    {
        var limiter = new PairingLimiter(new ManualClock());
        for (var i = 0; i < 1000; i++)
        {
            limiter.TryAttempt(PairingLimiter.PeerKey(IPAddress.Parse($"127.0.{i / 250}.{(i % 250) + 1}"))); // every loopback address is one peer
        }

        Assert.False(limiter.IsLocked);
        Assert.Equal(PairingVerdict.Allowed, limiter.TryAttempt(PairingLimiter.PeerKey(IPAddress.Parse("192.168.1.20"))));
    }

    [Fact]
    public void Pairing_LocksForEveryone_AfterTheOverallLimit_FromSeveralPeers_UntilANewPin()
    {
        var peers = PairingLimiter.MaxFailures / PairingLimiter.MaxFailuresPerPeer;
        Assert.True(peers > 1); // so a single peer can never reach it

        var clock = new ManualClock();
        var locking = new PairingLimiter(clock);
        for (var p = 0; p < peers; p++)
        {
            for (var i = 0; i < PairingLimiter.MaxFailuresPerPeer; i++)
            {
                if (i == PairingLimiter.FailuresBeforePause)
                {
                    clock.Advance(PairingLimiter.PeerPause);
                }

                Assert.Equal(PairingVerdict.Allowed, locking.TryAttempt($"10.0.0.{p}"));
            }
        }

        Assert.True(locking.IsLocked);
        Assert.Equal(PairingVerdict.Locked, locking.TryAttempt("10.0.0.200"));
        locking.Reset();
        Assert.False(locking.IsLocked);
        Assert.Equal(PairingVerdict.Allowed, locking.TryAttempt("10.0.0.200"));
    }

    [Theory]
    [InlineData(null, "?")]
    [InlineData("127.0.0.1", "loopback")]
    [InlineData("127.45.6.7", "loopback")]
    [InlineData("::1", "loopback")]
    [InlineData("::ffff:127.0.0.1", "loopback")]
    [InlineData("192.168.1.20", "192.168.1.20")]
    [InlineData("::ffff:192.168.1.20", "192.168.1.20")]
    [InlineData("fe80::1:2:3:4", "FE80000000000000")]
    [InlineData("fd00:1:2:3:aaaa:bbbb:cccc:dddd", "FD00000100020003")]
    public void Pairing_PeerKeys(string? address, string expected) =>
        Assert.Equal(expected, PairingLimiter.PeerKey(address is null ? null : IPAddress.Parse(address)));

    private sealed class ManualClock : TimeProvider
    {
        private long _ticks;

        public override long TimestampFrequency => TimeSpan.TicksPerSecond;

        public override long GetTimestamp() => _ticks;

        public void Advance(TimeSpan by) => _ticks += by.Ticks;
    }
}
