using SpaceDeck.Core.GpuHost;

namespace SpaceDeck.Core.Tests;

public class ChildExitCodesTests
{
    [Theory]
    [InlineData(0, "0")]
    [InlineData(1, "1")]
    [InlineData(-1073741819, "0xC0000005, access violation")]
    [InlineData(-1073740791, "0xC0000409, fail-fast / stack buffer overrun")]
    [InlineData(-532462766, "0xE0434352, unhandled .NET exception")]
    [InlineData(-1, "0xFFFFFFFF, ended by the collector")]
    [InlineData(0x12345678, "0x12345678")]
    public void Describe_ShowsCodesAsWindowsToolsDo(int exitCode, string expected)
    {
        Assert.Equal(expected, ChildExitCodes.Describe(exitCode));
    }
}
