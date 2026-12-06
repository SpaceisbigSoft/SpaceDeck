using System.Text;
using SpaceDeck.Core.Export;

namespace SpaceDeck.Core.Tests;

public class EndpointAuthTests
{
    [Theory]
    [InlineData("Bearer abc123", "abc123")]
    [InlineData("bearer  abc123 ", "abc123")]
    [InlineData("Bearer ", null)]
    [InlineData("", null)]
    [InlineData(null, null)]
    [InlineData("Digest abc", null)]
    [InlineData("Basic !!notbase64!!", null)]
    public void TokenFrom_ReadsBearerTokens(string? header, string? expected)
    {
        Assert.Equal(expected, EndpointAuth.TokenFrom(header));
    }

    [Theory]
    [InlineData("homeassistant:abc123", "abc123")]
    [InlineData(":abc123", "abc123")]
    [InlineData("abc123:", "abc123")]
    [InlineData("abc123", "abc123")]
    [InlineData("user:pa:ss", "pa:ss")]
    [InlineData(":", null)]
    public void TokenFrom_ReadsBasicPasswordOrUserName(string credentials, string? expected)
    {
        var header = "Basic " + Convert.ToBase64String(Encoding.UTF8.GetBytes(credentials));

        Assert.Equal(expected, EndpointAuth.TokenFrom(header));
    }

    [Fact]
    public void TokenFrom_RejectsInvalidUtf8()
    {
        Assert.Null(EndpointAuth.TokenFrom("Basic " + Convert.ToBase64String(new byte[] { 0x3A, 0xFF, 0xFE })));
    }
}
