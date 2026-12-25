using SpaceDeck.Core.Alerts;
using SpaceDeck.Core.Automation;
using SpaceDeck.Core.Calculated;
using SpaceDeck.Core.Customization;
using SpaceDeck.Core.Model;

namespace SpaceDeck.Core.Tests;

/// <summary>A new card of the same maker gets the old one's sensor ids for other readings: what was set for them must not follow the number.</summary>
public class SwappedSensorsTests
{
    private const string Old = "NVIDIA GeForce RTX 3060 Ti";
    private const string New = "NVIDIA GeForce RTX 4070";
    private const string A = "lhm:/gpu-nvidia/0/temperature/0";
    private const string B = "lhm:/gpu-nvidia/0/temperature/2";
    private const string C = "lhm:/gpu-nvidia/0/temperature/3";

    private static SensorCustomizations Data(string card = Old) => new()
    {
        Known =
        {
            [A] = new KnownSensor { Name = "GPU Core", Kind = SensorKind.Temperature, Hardware = card },
            [B] = new KnownSensor { Name = "GPU Hot Spot", Kind = SensorKind.Temperature, Hardware = card },
        },
    };

    private static bool Track(SensorCustomizations data, string card, string a, string b, params string[] settings)
    {
        var changed = SwappedSensors.Track(data, [new(A, a, SensorKind.Temperature, card), new(B, b, SensorKind.Temperature, card), new(C, "GPU Memory", SensorKind.Temperature, card)], id => id == A ? settings : []);
        data.Known[A] = new KnownSensor { Name = a, Kind = SensorKind.Temperature, Hardware = card }; // as the app does next
        data.Known[B] = new KnownSensor { Name = b, Kind = SensorKind.Temperature, Hardware = card };
        return changed;
    }

    [Fact]
    public void AnotherCardsIds_AreRemembered_WithWhatWasSet()
    {
        var data = Data();
        Assert.False(Track(data, Old, "GPU Core", "GPU Hot Spot", "limits"));
        Assert.True(Track(data, New, "GPU Hot Spot", "GPU Hot Spot", "limits"));

        Assert.Equal([A, B], data.Swapped.Keys.Order()); // the new card's own third sensor was nobody's
        Assert.Equal(("GPU Core", Old, false), (data.Swapped[A].Name, data.Swapped[A].Hardware, data.Swapped[A].Settled));
        Assert.Equal(["limits"], data.Swapped[A].Settings);
        Assert.True(data.Swapped[B].Settled); // the same reading

        Assert.False(Track(data, New, "GPU Hot Spot", "GPU Hot Spot", "limits", "history")); // the next start
        Assert.Equal(["limits"], data.Swapped[A].Settings); // set since: the new card's
    }

    [Fact]
    public void TheOldCardBackAgain_NeedsNoDecision_UnlessItWasMade()
    {
        var data = Data();
        Track(data, New, "GPU Hot Spot", "GPU Core", "limits");
        Track(data, Old, "GPU Core", "GPU Hot Spot", "limits");
        Assert.DoesNotContain(A, data.Swapped.Keys);

        Track(data, New, "GPU Hot Spot", "GPU Core", "limits");
        data.Swapped[A].Settled = true; // moved: now they are the new card's
        Track(data, Old, "GPU Core", "GPU Hot Spot", "limits");
        Assert.Equal(("GPU Hot Spot", New, false), (data.Swapped[A].Name, data.Swapped[A].Hardware, data.Swapped[A].Settled));
    }

    [Fact]
    public void ACardWhoseDriverIsNotReady_IsNoOtherCard()
    {
        var data = Data();
        Assert.False(SwappedSensors.Track(data, [new(A, "GPU", SensorKind.Temperature, "NVIDIA")], _ => ["limits"]));
    }

    [Fact]
    public void TheFile_KeepsThem_AndReadsOlderOnes()
    {
        var data = Data();
        Track(data, New, "GPU Hot Spot", "GPU Core", "limits");
        var read = CustomizationStore.Parse(CustomizationStore.Serialize(data))!;
        Assert.Equal(("GPU Core", Old), (read.Swapped[A].Name, read.Swapped[A].Hardware));
        Assert.Equal(["limits"], read.Swapped[A].Settings);
        Assert.Empty(CustomizationStore.Parse("{}")!.Swapped);
        Assert.Empty(CustomizationStore.Parse("{\"swapped\":{\"x\":null}}")!.Swapped);
        Assert.Empty(CustomizationStore.Parse("{\"swapped\":{\"x\":{\"name\":\"a\",\"hardware\":\"b\",\"settings\":null}}}")!.Swapped["x"].Settings);
    }

    [Fact]
    public void TheNotice_NamesBothCardsAndWhatIsAffected()
    {
        Assert.Equal("RTX 4070 numbers its sensors differently than RTX 3060 Ti: 1 alert limit now goes by another reading.", new SwapNotice("RTX 3060 Ti", "RTX 4070", 1, 0, 0).Text);
        Assert.Equal("RTX 4070 numbers its sensors differently than RTX 3060 Ti: 2 alert limits, 1 switching rule and 3 other settings now go by another reading.",
            new SwapNotice("RTX 3060 Ti", "RTX 4070", 2, 1, 3).Text);
    }

    private sealed class Pc
    {
        public List<AlertRule> Limits { get; } = [];

        public List<AutomationRule> Rules { get; } = [];

        public List<CalculatedSensor> Calculated { get; } = [];

        public List<string> History { get; } = [];

        public Dictionary<string, SensorOverride> Own { get; } = [];

        public SensorSettings Settings => new(Limits, Rules, Calculated, History, Own);
    }

    [Fact]
    public void TwoSensorsThatChangedPlaces_AreSwappedWithEverything()
    {
        var pc = new Pc
        {
            Limits = { new AlertRule { SensorId = A, WarningAbove = 80 }, new AlertRule { SensorId = B, WarningAbove = 97 } },
            Rules = { new AutomationRule { Id = "r", SensorId = A }, new AutomationRule { Id = "s", SensorId = B } },
            Calculated = { new CalculatedSensor { Id = "c", Inputs = [A, B] } }, // a difference: the order matters
            History = { A, B },
            Own = { [A] = new SensorOverride { Name = "Chip" }, [B] = new SensorOverride { Offset = 2 } },
        };
        SensorMove[] moves = [new(A, B), new(B, A)];
        Assert.Equal("alert limits, 1 switching rule, 1 calculated sensor, History, correction", pc.Settings.UsesOf(B, null, moves, []).Text);

        pc.Settings.Move(moves, []);

        Assert.Equal([(B, 80), (A, 97)], pc.Limits.Select(r => (r.SensorId, r.WarningAbove)));
        Assert.Equal([B, A], pc.Rules.Select(r => r.SensorId));
        Assert.Equal([B, A], pc.Calculated[0].Inputs);
        Assert.Equal([B, A], pc.History);
        Assert.Equal(("Chip", 2), (pc.Own[B].Name, pc.Own[A].Offset));
    }

    [Fact]
    public void WhatWasSetSinceTheSwap_Stays()
    {
        var pc = new Pc { Limits = { new AlertRule { SensorId = A } }, Rules = { new AutomationRule { Id = "old", SensorId = A }, new AutomationRule { Id = "new", SensorId = A } } };
        SensorMove[] moves = [new(A, B, ["rule:old"])];
        Assert.Equal("1 switching rule", pc.Settings.UsesOf(A, ["rule:old"], moves, []).Text);
        pc.Settings.Move(moves, []);
        Assert.Equal([B, A], pc.Rules.Select(r => r.SensorId));
        Assert.Equal(A, pc.Limits[0].SensorId);
    }

    [Fact]
    public void ANewSensorsOwnLimitsAndName_Stay_AndTheListSaysSo()
    {
        var pc = new Pc
        {
            Limits = { new AlertRule { SensorId = A, WarningAbove = 80 }, new AlertRule { SensorId = B, WarningAbove = 97 } },
            Own = { [A] = new SensorOverride { Name = "Old" }, [B] = new SensorOverride { Name = "New" } },
        };
        SensorMove[] moves = [new(A, B)];
        Assert.Equal("alert limits (the new sensor keeps its own), name (the new sensor keeps its own)", pc.Settings.UsesOf(A, null, moves, []).Text);
        pc.Settings.Move(moves, []);
        Assert.Equal((B, 97), (Assert.Single(pc.Limits).SensorId, pc.Limits[0].WarningAbove));
        Assert.Equal("New", Assert.Single(pc.Own).Value.Name);
    }

    /// <summary>The old card's memory temperature has no counterpart, and the core temperature moves to its number.</summary>
    [Fact]
    public void LimitsWithoutACounterpart_MakeRoom_AndTheListSaysSo()
    {
        var pc = new Pc { Limits = { new AlertRule { SensorId = C, WarningAbove = 95 }, new AlertRule { SensorId = A, WarningAbove = 80 } } };
        SensorMove[] moves = [new(A, C)];
        SensorMove[] stranded = [new(C, C)];
        Assert.Equal("alert limits (removed)", pc.Settings.UsesOf(C, null, moves, stranded).Text);
        Assert.Equal("alert limits", pc.Settings.UsesOf(A, null, moves, stranded).Text);
        pc.Settings.Move(moves, stranded);
        Assert.Equal((C, 80), (Assert.Single(pc.Limits).SensorId, pc.Limits[0].WarningAbove));

        pc = new Pc { Limits = { new AlertRule { SensorId = C, WarningAbove = 95 } } }; // nobody wants its place: the user decides
        pc.Settings.Move(moves, stranded);
        Assert.Equal(C, Assert.Single(pc.Limits).SensorId);
    }

    [Fact]
    public void ATotalNeverCountsASensorTwice()
    {
        var pc = new Pc { Calculated = { new CalculatedSensor { Id = "c", Inputs = [A, B, C] } } };
        SensorMove[] moves = [new(A, B), new(B, C)]; // C is an input and stays, so B stays, so A does
        Assert.True(pc.Settings.UsesOf(A, null, moves, []).IsEmpty);
        pc.Settings.Move(moves, []);
        Assert.Equal([A, B, C], pc.Calculated[0].Inputs);
    }
}
