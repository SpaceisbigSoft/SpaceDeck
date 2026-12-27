using SpaceDeck.Core.Accessibility;
using SpaceDeck.Core.Formatting;
using SpaceDeck.Core.Model;
using SpaceDeck.Core.Readings;

namespace SpaceDeck.Core.Tests;

/// <summary>What a screen reader is told, and what is taken over from Windows' accessibility settings.</summary>
public class AccessibilityTests
{
    private static TimeSpan At(double seconds) => TimeSpan.FromSeconds(seconds);

    [Theory]
    [InlineData("CPU package is 97 °C, warns at 95. Since 9:14 PM.", "CPU package is 98.5 °C, warns at 95. Since 9:15 PM.")]
    [InlineData("Pump is 1,690 RPM, warns at or below 1700.", "Pump is 890 RPM, warns at or below 1700.")]
    [InlineData("VRAM used is 85 % (6.8 of 8 GB), warns at 80 %.", "VRAM used is 9 % (0.7 of 8 GB), warns at 80 %.")]
    [InlineData("Downloading… 4 %", "Downloading… 57 %")]
    [InlineData("Downloading… 3 MB", "Downloading… 14 MB")]
    [InlineData("Recording… 0:09 (stops by itself after 10 minutes).", "Recording… 1:10 (stops by itself after 10 minutes).")]
    [InlineData("All 156 sensors reading.", "All 1,157 sensors reading.")]
    [InlineData("+12V is 11.31 V, critical below 11.4.", "+12V is 11.2 V, critical below 11.4.")]
    [InlineData("Playing: 12 frames a second", "Playing: 30 frames a second")]
    [InlineData("200 °F", "199 °F")]
    public void ATickingNumber_IsNoNews(string before, string after)
    {
        var line = new SpokenChanges();
        line.Start(before);
        Assert.Null(line.Next(after, At(100)));
    }

    [Theory]
    [InlineData("All 156 sensors reading, none past a limit.", "CPU package is 97 °C, warns at 95.")]
    [InlineData("CPU package is 97 °C, warns at 95.", "CPU package is 101 °C, critical from 100.")]
    [InlineData("System Fan #1 is 0 RPM.", "System Fan #4 is 0 RPM.")]
    [InlineData("+12V is 11.2 V.", "+5V is 4.2 V.")]
    [InlineData("CPU is 97 °C. 2 more alerts.", "CPU is 97 °C. 3 more alerts.")]
    [InlineData("Imported 5 sensor settings.", "Imported 12 sensor settings.")]
    [InlineData("2 sensors missing.", "3 sensors missing.")]
    [InlineData("", "Saved.")]
    public void OtherWords_AreSaidAtOnce_AndOnlyOnce(string before, string after)
    {
        var line = new SpokenChanges();
        line.Start(before);
        Assert.Equal(TimeSpan.Zero, line.Next(after, At(100)));
        Assert.Null(line.Next(after, At(101)));
        Assert.Null(line.Next(after, At(1000)));
    }

    [Fact]
    public void WhatALineSaysWhenItAppears_IsNoNews()
    {
        var line = new SpokenChanges();
        line.Start("Saved.");
        Assert.Null(line.Next("Saved.", At(0)));
    }

    [Fact]
    public void ManyChangesInARow_AreSaidWithAGap_UnlessTheyAnswerTheUser()
    {
        var line = new SpokenChanges();
        Assert.Equal(TimeSpan.Zero, line.Next("Starting…", At(10)));
        Assert.Equal(At(2), line.Next("Checking…", At(11)));
        Assert.Equal(At(1), line.Next("Done.", At(12))); // "Checking…" was never said
        Assert.Equal(TimeSpan.Zero, line.Next("Done.", At(13)));

        Assert.Equal(TimeSpan.Zero, line.Next("Not a time.", At(13.1), isUrgent: true));
    }

    [Fact]
    public void BackAndForth_IsNotSaidAgainAndAgain_ButTheLastStateIsSaidInTheEnd()
    {
        var line = new SpokenChanges();
        line.Start("Calm");
        Assert.Equal(TimeSpan.Zero, line.Next("Warning", At(0)));
        Assert.Equal(TimeSpan.Zero, line.Next("Calm", At(5)));
        Assert.Equal(TimeSpan.Zero, line.Next("Warning", At(10))); // back again: must not wait
        Assert.Equal(TimeSpan.Zero, line.Next("Calm", At(14)));
        Assert.Equal(At(12), line.Next("Warning", At(18))); // the third time in 30 s
        Assert.Null(line.Next("Calm", At(19)));
        Assert.Equal(At(5), line.Next("Warning", At(25)));
        Assert.Equal(TimeSpan.Zero, line.Next("Warning", At(30)));
    }

    [Fact]
    public void AnAnswerToTheUser_IsNeverHeldBack()
    {
        var line = new SpokenChanges();
        for (var i = 0; i < 4; i++)
        {
            Assert.Equal(TimeSpan.Zero, line.Next("Not a date.", At(2 * i), isUrgent: true));
            Assert.Equal(TimeSpan.Zero, line.Next("Not a time.", At((2 * i) + 1), isUrgent: true));
        }
    }

    [Fact]
    public void AMessageThatWentAway_IsSaidAgainWhenItComesBack()
    {
        var line = new SpokenChanges();
        Assert.Equal(TimeSpan.Zero, line.Next("Layout saved.", At(0)));
        Assert.Null(line.Next("", At(4)));
        Assert.Equal(TimeSpan.Zero, line.Next("Layout saved.", At(8)));
    }

    [Theory]
    [InlineData("Nord", true, true, false, false, "Nord")]
    [InlineData("Nord", true, true, true, false, "HighContrast")]
    [InlineData("Nord", true, true, true, true, "HighContrast")]
    [InlineData("Nord", true, false, true, false, "Nord")] // switched off: the chosen look stays
    [InlineData("Nord", false, true, true, false, "HighContrast")]
    [InlineData("Monochrome", false, true, true, true, "Monochrome")] // classic: stock controls would write black on black
    [InlineData("HighContrast", true, true, false, false, "HighContrast")]
    public void AContrastTheme_BringsTheHighContrastSkin(string chosen, bool newLook, bool follows, bool isOn, bool isLight, string shown) =>
        Assert.Equal(shown, WindowsAids.SkinToShow(chosen, newLook, follows, isOn, isLight));

    [Fact]
    public void AnUpdateBesideAContrastTheme_KeepsTheLook()
    {
        Assert.False(WindowsAids.FollowsAtFirst(isOn: true));
        Assert.True(WindowsAids.FollowsAtFirst(isOn: false));
    }

    [Theory]
    [InlineData(100, 1.0)]
    [InlineData(109, 1.0)]
    [InlineData(115, 1.1)]
    [InlineData(150, 1.25)]
    [InlineData(225, 1.25)]
    [InlineData(0, 1.0)]
    public void ANewInstallation_StartsWithWindowsTextSize(int percent, double scale) => Assert.Equal(scale, WindowsAids.FirstScale(percent));

    [Fact]
    public void ANewInstallation_IsLightOrDark_LikeWindows() =>
        Assert.Equal(("Monochrome", "MonochromeDark"), (WindowsAids.FirstSkin(true), WindowsAids.FirstSkin(false)));

    [Theory]
    [InlineData("CPU", SensorKind.Temperature, HardwareKind.SuperIo, "Measured by the motherboard")]
    [InlineData("CPU Package", SensorKind.Temperature, HardwareKind.Cpu, "This is the one to watch")]
    [InlineData("CPU", SensorKind.Temperature, HardwareKind.SuperIo, "listed under the processor")] // no name: AMD has no CPU Package
    [InlineData("Core (Tctl/Tdie)", SensorKind.Temperature, HardwareKind.Cpu, "This is the one to watch")]
    [InlineData("Core (Tdie)", SensorKind.Temperature, HardwareKind.Cpu, "This is the one to watch")]
    [InlineData("Core (Tctl)", SensorKind.Temperature, HardwareKind.Cpu, "higher than the real temperature")]
    [InlineData("Package", SensorKind.Temperature, HardwareKind.Cpu, "wrong value now and then")]
    [InlineData("CCD2 (Tdie)", SensorKind.Temperature, HardwareKind.Cpu, "(CCD)")]
    [InlineData("CCDs Max (Tdie)", SensorKind.Temperature, HardwareKind.Cpu, "The hottest")]
    [InlineData("Core Max", SensorKind.Temperature, HardwareKind.Cpu, "hottest of the processor")]
    [InlineData("GPU Hot Spot", SensorKind.Temperature, HardwareKind.Gpu, "limits of its own")]
    [InlineData("PCH", SensorKind.Temperature, HardwareKind.SuperIo, "chipset")]
    [InlineData("CPU Fan", SensorKind.Control, HardwareKind.SuperIo, "in percent")]
    [InlineData("VSB", SensorKind.Voltage, HardwareKind.SuperIo, "while the PC is off")]
    public void ACommonName_IsExplained(string name, SensorKind kind, HardwareKind hardware, string part) =>
        Assert.Contains(part, SensorHints.For(name, kind, hardware), StringComparison.Ordinal);

    [Theory]
    [InlineData("CPU Package", SensorKind.Power, HardwareKind.Cpu)]
    [InlineData("CPU", SensorKind.Load, HardwareKind.Cpu)]
    [InlineData("System", SensorKind.Temperature, HardwareKind.SuperIo)]
    [InlineData(null, SensorKind.Temperature, HardwareKind.Other)]
    public void AnotherName_IsNot(string? name, SensorKind kind, HardwareKind hardware) => Assert.Null(SensorHints.For(name, kind, hardware));

    /// <summary>The tile shows 99 % until the limit is reached; the spoken words said 100.</summary>
    [Fact]
    public void JustBelowALimit_IsNotSpokenAsAllTheWay()
    {
        Assert.StartsWith("99", RulerWords.OfShare(0.996), StringComparison.Ordinal);
        Assert.StartsWith("69", RulerWords.OfShare(0.69), StringComparison.Ordinal);
        Assert.Equal("past its warning limit", RulerWords.OfShare(1));
    }
}
