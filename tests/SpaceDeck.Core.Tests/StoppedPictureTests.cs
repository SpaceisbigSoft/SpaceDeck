using System.Security.Cryptography;
using SpaceDeck.Core.Model;
using SpaceDeck.Core.Screens;

namespace SpaceDeck.Core.Tests;

public sealed class StoppedPictureTests
{
    /// <summary>
    /// The very picture that another decoder (Pillow, 2026-12-25) read as 480 × 480 with every pixel 0, 0, 0. After a change of the
    /// encoder, look at the new one the same way before its hash goes here: a wrong one would stay on the cooler while the PC is off.
    /// </summary>
    [Fact]
    public void TheBlackPicture_IsTheOneSeenToBeBlack() =>
        Assert.Equal("1A80C79E78A0C6D0DB66566A59E31C5F90D314EFC13780D7C4CEBFF19A697C4F", Convert.ToHexString(SHA256.HashData(ScreenRest.Black(new ScreenInfo(480, 480)))));
}
