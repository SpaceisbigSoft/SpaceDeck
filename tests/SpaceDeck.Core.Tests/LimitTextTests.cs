using System.Globalization;
using SpaceDeck.Core.Alerts;

namespace SpaceDeck.Core.Tests;

public class LimitTextTests
{
    private static readonly CultureInfo Culture = CultureInfo.InvariantCulture;

    [Theory]
    [InlineData(1.23456, false, "1.235")]
    [InlineData(81.23456, true, "178.222")]
    public void ALimitNobodyChanged_StaysExact(double saved, bool isFahrenheit, string shown)
    {
        Assert.Equal(shown, LimitText.Show(saved, isFahrenheit, Culture));
        Assert.True(LimitText.TryRead($" {shown} ", saved, isFahrenheit, Culture, out var value));
        Assert.Equal(saved, value);
    }

    [Theory]
    [InlineData("194", 81.5, true, 90.0)]
    [InlineData("81", 81.5, false, 81.0)]
    [InlineData("1.235", null, false, 1.235)]
    [InlineData("  ", 81.5, false, null)] // taken away
    public void AChangedLimit_IsRead(string text, double? saved, bool isFahrenheit, double? expected)
    {
        Assert.True(LimitText.TryRead(text, saved, isFahrenheit, Culture, out var value));
        Assert.Equal(expected, value);
    }

    [Theory]
    [InlineData("1e308", true)] // a number, but not in °C
    [InlineData("1e999", false)]
    [InlineData("NaN", false)]
    [InlineData("hot", false)]
    public void WhatIsNoNumber_IsRefused(string text, bool isFahrenheit)
    {
        Assert.False(LimitText.TryRead(text, 80, isFahrenheit, Culture, out var value));
        Assert.Null(value);
    }
}
