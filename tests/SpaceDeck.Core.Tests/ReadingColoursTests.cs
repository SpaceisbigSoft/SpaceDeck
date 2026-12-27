using System.Globalization;
using SpaceDeck.Core.Dashboards;
using SpaceDeck.Core.Formatting;
using SpaceDeck.Core.Model;

namespace SpaceDeck.Core.Tests;

public sealed class ReadingColoursTests
{
    private static double Contrast(string hex, string back)
    {
        static byte[] Rgb(string h) => [.. new[] { 1, 3, 5 }.Select(i => byte.Parse(h.AsSpan(i, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture))];
        var (a, b) = (Rgb(hex), Rgb(back));
        return ColorContrast.Ratio(a[0], a[1], a[2], b[0], b[1], b[2]);
    }

    [Theory]
    [InlineData(SensorKind.Temperature, ReadingColour.Temperature)]
    [InlineData(SensorKind.Load, ReadingColour.Load)]
    [InlineData(SensorKind.Level, ReadingColour.Load)]
    [InlineData(SensorKind.Power, ReadingColour.Power)]
    [InlineData(SensorKind.Voltage, ReadingColour.Voltage)]
    [InlineData(SensorKind.Fan, ReadingColour.Fan)]
    [InlineData(SensorKind.Control, ReadingColour.Fan)]
    [InlineData(SensorKind.Clock, ReadingColour.Clock)]
    [InlineData(SensorKind.SmallData, ReadingColour.Data)]
    [InlineData(SensorKind.Throughput, ReadingColour.Data)]
    [InlineData(SensorKind.Current, ReadingColour.Other)]
    public void EachKind_HasItsColour(SensorKind kind, ReadingColour expected) => Assert.Equal(expected, ReadingColours.Of(kind));

    [Fact]
    public void Defaults_AreAllDifferent_AndNamed()
    {
        var all = Enum.GetValues<ReadingColour>();
        Assert.Distinct(all.Select(ReadingColours.Default));
        Assert.Distinct(all.Select(ReadingColours.NameOf));
        Assert.All(all, c => Assert.Equal(ReadingColours.Default(c), ReadingColours.Normalize(ReadingColours.Default(c))));
    }

    [Fact]
    public void TheUsersColour_ComesBeforeTheDefault_AndOneForAllBeforeBoth()
    {
        var spec = new TileSpec { Type = WidgetType.Devices };
        Assert.Equal("#efb577", ReadingColours.For(spec, SensorKind.Temperature));
        spec.KindColours = new() { ["Temperature"] = "#FF0000" };
        Assert.Equal(("#ff0000", "#a8d978"), (ReadingColours.For(spec, SensorKind.Temperature), ReadingColours.For(spec, SensorKind.Load)));
        spec.OneColour = "#123456";
        Assert.All(Enum.GetValues<SensorKind>(), k => Assert.Equal("#123456", ReadingColours.For(spec, k)));
        spec.OneColour = "nonsense";
        Assert.Equal("#ff0000", ReadingColours.For(spec, SensorKind.Temperature));
    }

    [Theory]
    [InlineData("#70BAFF", "#70baff")]
    [InlineData(" 70baff ", "#70baff")]
    [InlineData("#abc", "#aabbcc")]
    [InlineData("", null)]
    [InlineData(null, null)]
    [InlineData("#70baf", null)]
    [InlineData("#70baffff", null)]
    [InlineData("orange", null)]
    public void TypedColours(string? text, string? expected) => Assert.Equal(expected, ReadingColours.Normalize(text));

    /// <summary>The backgrounds of the light skins and the lightest dark ones.</summary>
    [Fact]
    public void AnyColour_CanBeSeen_AndTheDefaultsStayAsTheyAreOnDark()
    {
        Assert.All(Enum.GetValues<ReadingColour>().Select(ReadingColours.Default), c => Assert.Equal(c, ReadingColours.Readable(c, darkBackground: true)));
        foreach (var colour in Enum.GetValues<ReadingColour>().Select(ReadingColours.Default).Concat(["#000000", "#ffffff", "#0000ff", "#ffff00", "#777777", "no colour"]))
        {
            Assert.All(new[] { "#f3f3f3", "#ebebeb", "#f5f1e8", "#ffffff" }, back => Assert.InRange(Contrast(ReadingColours.Readable(colour, darkBackground: false), back), 3, 21));
            Assert.All(new[] { "#2e3440", "#323845", "#282a36", "#151515", "#000000" }, back => Assert.InRange(Contrast(ReadingColours.Readable(colour, darkBackground: true), back), 3, 21));
        }

        Assert.Distinct(Enum.GetValues<ReadingColour>().Select(c => ReadingColours.Readable(ReadingColours.Default(c), darkBackground: false)));
    }
}
