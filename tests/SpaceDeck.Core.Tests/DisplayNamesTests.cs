using SpaceDeck.Core.Formatting;

namespace SpaceDeck.Core.Tests;

public class DisplayNamesTests
{
    [Theory]
    [InlineData("Intel Core i9-14900K", "Core i9-14900K")]
    [InlineData("13th Gen Intel(R) Core(TM) i7-13700K", "Core i7-13700K")]
    [InlineData("Intel(R) Core(TM) i5-8400 CPU @ 2.80GHz", "Core i5-8400")]
    [InlineData("AMD Ryzen 9 7950X 16-Core Processor", "Ryzen 9 7950X")]
    [InlineData("AMD Ryzen Threadripper PRO 7995WX 96-Cores", "Ryzen Threadripper PRO 7995WX")]
    [InlineData("AMD Ryzen Threadripper 7980X 64-Cores", "Ryzen Threadripper 7980X")]
    [InlineData("AMD Ryzen 5 5600G with Radeon Graphics", "Ryzen 5 5600G")]
    [InlineData("NVIDIA GeForce RTX 3060 Ti", "RTX 3060 Ti")]
    [InlineData("NVIDIA NVIDIA GeForce GTX 1080", "GTX 1080")]
    [InlineData("NVIDIA GeForce 210", "GeForce 210")]
    [InlineData("AMD Radeon RX 7900 XTX", "RX 7900 XTX")]
    [InlineData("AMD Radeon(TM) Graphics", "Radeon Graphics")]
    [InlineData("Intel Arc A770 Graphics", "Arc A770 Graphics")]
    [InlineData("Intel UHD Graphics 770", "UHD Graphics 770")]
    [InlineData("Intel Ethernet I226-V", "Intel Ethernet I226-V")]
    [InlineData("NVIDIA", "NVIDIA")]
    public void Short_LeavesTheModel(string name, string expected) => Assert.Equal(expected, DisplayNames.Short(name));

    [Theory]
    [InlineData("G Skill Intl - F5-8000J4048F24G (#3)", "G Skill Intl - F5-8000J4048F24G (#3)")]
    [InlineData("Nuvoton NCT6687D", "Nuvoton NCT6687D")]
    [InlineData("  MSI PRO   Z790-A WIFI (MS-7E07) ", "MSI PRO Z790-A WIFI (MS-7E07)")]
    [InlineData("Intel Core i9-14900K", "Intel Core i9-14900K")]
    [InlineData("P-Core #1 Distance to TjMax", "P-Core #1 Distance to TjMax")]
    public void Sanitize_KeepsRealNames(string input, string expected)
    {
        Assert.Equal(expected, DisplayNames.Sanitize(input, "Fallback"));
    }

    [Theory]
    [InlineData("e\u0001z\u0083\u0010>\u00b6>\u00b6>} (#1)", "Memory module (#1)")]
    [InlineData("\u0000\u0000\u0000", "Memory module")]
    [InlineData("?>?>}", "Memory module")]
    [InlineData("", "Memory module")]
    [InlineData(null, "Memory module")]
    public void Sanitize_FallsBackForGarbage(string? input, string expected)
    {
        Assert.Equal(expected, DisplayNames.Sanitize(input, "Memory module"));
    }

    [Fact]
    public void Sanitize_StripsControlCharactersFromOtherwiseGoodNames()
    {
        Assert.Equal("CPU Fan", DisplayNames.Sanitize("CPU\tFan\n", "x"));
    }
}
