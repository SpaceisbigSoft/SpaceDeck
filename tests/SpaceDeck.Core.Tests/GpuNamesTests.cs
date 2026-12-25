using SpaceDeck.Core.Model;

namespace SpaceDeck.Core.Tests;

public sealed class GpuNamesTests
{
    [Theory]
    [InlineData("Intel(R) UHD Graphics 770", true)]
    [InlineData("Intel(R) Iris(R) Xe Graphics", true)]
    [InlineData("Intel(R) Arc(TM) Graphics", true)]
    [InlineData("Intel(R) Arc(TM) 140V GPU (16GB)", true)]
    [InlineData("Intel(R) Arc(TM) A770 Graphics", false)]
    [InlineData("Intel Arc B580", false)]
    [InlineData("Intel(R) Arc(TM) Pro A60", false)]
    [InlineData("AMD Radeon(TM) Graphics", true)]
    [InlineData("AMD Radeon(TM) Vega 8 Graphics", true)]
    [InlineData("AMD Radeon(TM) RX Vega 11 Graphics", true)]
    [InlineData("AMD Radeon 780M Graphics", true)]
    [InlineData("Radeon RX Vega 64", false)]
    [InlineData("Radeon RX Vega", false)]
    [InlineData("AMD Radeon RX 7900M", false)]
    [InlineData("AMD Radeon RX 9070 XT", false)]
    [InlineData("NVIDIA GeForce RTX 3060 Ti", false)]
    [InlineData(null, false)]
    public void GraphicsInTheProcessor_AreToldByTheirName(string? name, bool expected) => Assert.Equal(expected, GpuNames.IsIntegrated(name));
}
