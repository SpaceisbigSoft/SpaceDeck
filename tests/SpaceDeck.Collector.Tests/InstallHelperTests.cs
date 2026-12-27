using SpaceDeck.Core.Protocol;
using SpaceDeck.InstallHelper;

namespace SpaceDeck.Collector.Tests;

/// <summary>The installer's helper writes its one message by hand: the service must read it as meant.</summary>
public sealed class InstallHelperTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TheFrame_SwitchesTheGpusForNowAndNothingElse(bool isOn)
    {
        var frame = GpuFrame.For(isOn);
        using var stream = new MemoryStream(frame);
        Assert.Equal(new SetConfigRequest(null, null, null, GpuEnabled: isOn), await FrameCodec.ReadAsync(stream));
        Assert.Equal(frame.Length, stream.Position);
    }
}
