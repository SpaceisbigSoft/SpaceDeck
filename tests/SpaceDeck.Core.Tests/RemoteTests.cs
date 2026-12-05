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
}
