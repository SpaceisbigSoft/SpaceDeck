using SpaceDeck.Core.Alerts;

namespace SpaceDeck.Core.Tests;

public sealed class MemoryStickLimitsTests
{
    [Theory]
    [InlineData(new[] { "Thermal Sensor High Limit", "Thermal Sensor Critical High Limit" }, new[] { 60f, 90f }, 60, 90)]
    [InlineData(new[] { "Thermal Sensor High Limit", "Thermal Sensor Critical Limit" }, new[] { 70f, 95f }, 70, 95)]
    [InlineData(new[] { "Thermal Sensor High Limit", "Thermal Sensor Critical High Limit" }, new[] { 0f, 0f }, 55, 85)]
    [InlineData(new[] { "Thermal Sensor Low Limit", "Thermal Sensor Critical Low Limit" }, new[] { 45f, 50f }, 55, 85)]
    [InlineData(new[] { "Thermal Sensor High Limit" }, new[] { 95f }, 55, 85)]
    [InlineData(new[] { "Thermal Sensor High Limit" }, new[] { float.NaN }, 55, 85)]
    public void MemoryStickLimits_TakeTheSticksOwnWhenTheyMakeSense(string[] names, float[] values, double warning, double critical) =>
        Assert.Equal((warning, critical), MemoryStickLimits.From(names.Zip(values, (n, v) => (n, (float?)v))));
}
