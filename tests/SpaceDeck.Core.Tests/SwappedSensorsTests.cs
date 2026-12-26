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

    /// <summary>"NVIDIA" passes for any card: such a start must neither end a warning nor hide the swap from the next one.</summary>
    [Fact]
    public void AStartWithoutTheCardsName_ChangesNothing()
    {
        var data = Data();
        Track(data, New, "GPU Hot Spot", "GPU Core", "limits");
        Assert.False(Start(data, _ => ["limits"], new SensorNow(A, "GPU Core", SensorKind.Temperature, "NVIDIA")));
        Assert.False(data.Swapped[A].Settled);

        data = Data();
        Assert.False(Start(data, _ => ["limits"], new SensorNow(A, "GPU Core", SensorKind.Temperature, "NVIDIA")));
        Assert.Equal(Old, data.Known[A].Hardware);
        Assert.True(Start(data, _ => ["limits"], new SensorNow(A, "GPU Hot Spot", SensorKind.Temperature, New)));
        Assert.Equal(("GPU Core", Old, false), (data.Swapped[A].Name, data.Swapped[A].Hardware, data.Swapped[A].Settled));
        Assert.Equal(("GPU Hot Spot", New, "GPU Core"), (data.Known[A].Name, data.Known[A].Hardware, data.Known[A].FirstName));
    }

    /// <summary>One start of the app: what the ids were, then what they are.</summary>
    private static bool Start(SensorCustomizations data, Func<string, IReadOnlyList<string>> settingsOf, params SensorNow[] sensors)
    {
        var changed = SwappedSensors.Track(data, sensors, settingsOf);
        foreach (var sensor in sensors)
        {
            SwappedSensors.Remember(data, sensor);
        }

        return changed;
    }

    [Fact]
    public void WhatTheUserSetSince_IsNoLongerTheOldCards()
    {
        var data = Data();
        Track(data, New, "GPU Hot Spot", "GPU Core", "limits", "own", "rule:r");
        Assert.True(SwappedSensors.Claim(data, A, ["limits"]));
        Assert.False(SwappedSensors.Claim(data, A, ["limits", "history"]));
        Assert.Equal(["own", "rule:r"], SwappedSensors.MeantForAnother(data, A));
        SwappedSensors.Claim(data, A, ["own", "rule:r"]);
        Assert.True(data.Swapped[A].Settled); // nothing left to decide
        Assert.Empty(SwappedSensors.MeantForAnother(data, A));

        // The old card back: these limits were made for the new one.
        Track(data, Old, "GPU Core", "GPU Hot Spot", "limits");
        Assert.Equal(("GPU Hot Spot", New, false), (data.Swapped[A].Name, data.Swapped[A].Hardware, data.Swapped[A].Settled));
    }

    [Fact]
    public void ACardSwappedTwice_KeepsWhatEachOneLeft()
    {
        const string Third = "NVIDIA GeForce RTX 5080";
        var data = Data();
        Track(data, New, "GPU Hot Spot", "GPU Core", "limits");
        Track(data, Third, "GPU Memory Junction", "GPU Core", "limits", "rule:r"); // the rule was made for the second card
        Assert.Equal([("GPU Core", Old, "limits"), ("GPU Hot Spot", New, "rule:r")], SwappedSensors.Of(data, A).Select(e => (e.Name, e.Hardware, Assert.Single(e.Settings))));
        Assert.Equal(["GPU Core", "GPU Hot Spot", "GPU Memory Junction"], new[] { Old, New, Third }.Select(c => SwappedSensors.NameOn(data, A, c)));

        data = CustomizationStore.Parse(CustomizationStore.Serialize(data))!;
        Assert.Equal(["limits", "rule:r"], SwappedSensors.MeantForAnother(data, A));

        Track(data, New, "GPU Hot Spot", "GPU Core", "limits", "rule:r"); // the second one back: its rule fits again
        Assert.Equal(["limits"], SwappedSensors.MeantForAnother(data, A));
        Track(data, Old, "GPU Core", "GPU Hot Spot", "limits", "rule:r");
        Assert.Equal((New, "rule:r"), (data.Swapped[A].Hardware, Assert.Single(SwappedSensors.MeantForAnother(data, A))));
    }

    /// <summary>A name another maker uses for it is the same reading, unless the new card has the old name as well.</summary>
    [Theory]
    [InlineData("GPU Power", true)]
    [InlineData("GPU Core", false)]
    public void TheSameReadingUnderAnotherName_NeedsNoDecision(string other, bool settled)
    {
        const string Power = "lhm:/gpu-nvidia/0/power/0";
        var data = new SensorCustomizations { Known = { [Power] = new KnownSensor { Name = "GPU Core", Kind = SensorKind.Power, Hardware = Old } } };
        Start(data, _ => ["limits"], new(Power, "GPU Package", SensorKind.Power, New), new("lhm:/gpu-nvidia/0/power/1", other, SensorKind.Power, New));
        Assert.Equal(settled, data.Swapped[Power].Settled);
    }

    /// <summary>Two drives found in another order: both have a "Temperature", but the limits were made for one of them.</summary>
    [Fact]
    public void TwoDevicesThatChangedNumbers_NeedADecision_ThoughTheReadingsHaveOneName()
    {
        const string First = "lhm:/nvme/0/temperature/0";
        const string Second = "lhm:/nvme/1/temperature/0";
        static SensorNow Drive(string id, string name) => new(id, "Temperature", SensorKind.Temperature, name);
        var data = new SensorCustomizations();
        IReadOnlyList<string> Set(string id) => id == First ? ["limits"] : [];
        Start(data, Set, Drive(First, "Samsung SSD 980 PRO"), Drive(Second, "CT1000P3SSD8"));
        Start(data, Set, Drive(First, "CT1000P3SSD8"), Drive(Second, "Samsung SSD 980 PRO"));
        Assert.Equal(("Samsung SSD 980 PRO", false), (data.Swapped[First].Hardware, data.Swapped[First].Settled));
        Assert.True(data.Swapped[Second].Settled); // nothing was set

        data = new SensorCustomizations(); // a drive that was replaced, beside its twin: the same reading as before
        Start(data, Set, Drive(First, "Samsung SSD 980 PRO"), Drive(Second, "Samsung SSD 980 PRO"));
        Start(data, Set, Drive(First, "CT1000P3SSD8"), Drive(Second, "Samsung SSD 980 PRO"));
        Assert.True(data.Swapped[First].Settled);
    }

    [Fact]
    public void WhatTheUserPicked_IsForgotten_WhenEitherNumberIsAnotherSensors()
    {
        var data = Data();
        data.Chosen[C] = A;
        data.Chosen[B] = "lhm:/gpu-amd/0/temperature/0";
        Start(data, _ => [], new SensorNow(A, "GPU Core", SensorKind.Temperature, Old));
        Assert.Equal(2, data.Chosen.Count);
        Start(data, _ => [], new SensorNow(A, "GPU Core", SensorKind.Temperature, New), new SensorNow(B, "GPU Hot Spot", SensorKind.Temperature, New));
        Assert.Empty(data.Chosen);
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
        Assert.Equal("RTX 4070 has the sensor numbers RTX 3060 Ti had: 1 switching rule now goes by another reading.", new SwapNotice("RTX 3060 Ti", "RTX 4070", 0, 1, 0, IsMoved: true).Text);
        Assert.Equal("RTX 4070 replaced RTX 3060 Ti: 1 other setting still waits for your answer.", new SwapNotice("RTX 3060 Ti", "RTX 4070", 0, 0, 1, IsWaiting: true).Text);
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
        Assert.Equal("1 calculated sensor (not changed, the new sensor is in it already)", pc.Settings.UsesOf(A, null, moves, []).Text);
        Assert.Equal(["calc:c"], pc.Settings.LeftBy(moves[0], moves, [])); // so nothing is decided about it
        pc.Settings.Move(moves, []);
        Assert.Equal([A, B, C], pc.Calculated[0].Inputs);
    }

    private static SwappedSensor SwapCoreAndHotSpot(SensorCustomizations data, Pc pc)
    {
        Start(data, pc.Settings.KeysOf, new(A, "GPU Core", SensorKind.Temperature, Old), new(B, "GPU Hot Spot", SensorKind.Temperature, Old));
        NextStart(data, pc);
        return data.Swapped[A];
    }

    private static bool NextStart(SensorCustomizations data, Pc pc) =>
        Start(data, pc.Settings.KeysOf, new(A, "GPU Hot Spot", SensorKind.Temperature, New), new(B, "GPU Core", SensorKind.Temperature, New));

    /// <summary>The new sensor still has the old one's name, and the user hides it: the name moves on, the hiding stays.</summary>
    [Fact]
    public void HidingTheNewSensor_NeverHidesTheOther()
    {
        var data = new SensorCustomizations();
        var pc = new Pc { Own = { [A] = new SensorOverride { Name = "Chip" }, [B] = new SensorOverride { Offset = 2, Hidden = true } } };
        var entry = SwapCoreAndHotSpot(data, pc);
        Assert.Equal(["hidden", "own"], data.Swapped[B].Settings.Order());
        pc.Own[A] = new SensorOverride { Name = "Chip", Hidden = true };
        pc.Own[B] = new SensorOverride { Offset = 2 }; // and shows the other one
        SwappedSensors.Claim(data, A, [SensorSettings.HiddenKey]);
        SwappedSensors.Claim(data, B, [SensorSettings.HiddenKey]);
        pc.Settings.Move([new(A, B, entry.Settings), new(B, A, data.Swapped[B].Settings)], []);
        Assert.Equal(("Chip", 0, false), (pc.Own[B].Name, pc.Own[B].Offset, pc.Own[B].Hidden));
        Assert.Equal((null, 2, true), (pc.Own[A].Name, pc.Own[A].Offset, pc.Own[A].Hidden));
    }

    [Fact]
    public void WhatWasHiddenBeforeTheSwap_MovesOn()
    {
        var pc = new Pc { Own = { [A] = new SensorOverride { Hidden = true }, [B] = new SensorOverride { Name = "New" } } };
        SensorMove[] moves = [new(A, B, ["hidden"])];
        Assert.Equal("hidden", pc.Settings.UsesOf(A, ["hidden"], moves, []).Text);
        pc.Settings.Move(moves, []);
        Assert.Equal((B, "New", true), (Assert.Single(pc.Own).Key, pc.Own[B].Name, pc.Own[B].Hidden));
    }

    [Fact]
    public void ACalculationTheUserCorrected_IsNotTurnedBack()
    {
        var data = new SensorCustomizations();
        var pc = new Pc { Calculated = { new CalculatedSensor { Id = "c", Inputs = [B, A] } } };
        SwapCoreAndHotSpot(data, pc);
        var edited = new CalculatedSensor { Id = "c", Inputs = [A, B] };
        Assert.Empty(SensorSettings.ChangedInputs(pc.Calculated[0], new CalculatedSensor { Id = "c", Name = "Renamed", Inputs = [B, A] }));
        foreach (var id in SensorSettings.ChangedInputs(pc.Calculated[0], edited))
        {
            SwappedSensors.Claim(data, id, [SensorSettings.KeyOf(edited)]);
        }

        pc.Calculated[0] = edited;
        pc.Settings.Move([new(A, B, data.Swapped[A].Settings), new(B, A, data.Swapped[B].Settings)], []);
        Assert.Equal([A, B], pc.Calculated[0].Inputs);
        Assert.True(data.Swapped[A].Settled && data.Swapped[B].Settled);
    }

    [Fact]
    public void WhatTheUserTookAway_IsNoOldSetting_WhenItIsSetAgain()
    {
        var data = new SensorCustomizations();
        var pc = new Pc { History = { A } };
        var entry = SwapCoreAndHotSpot(data, pc);
        Assert.False(entry.Settled);
        pc.History.Clear();
        Assert.True(NextStart(data, pc));
        Assert.True(entry.Settled);
        pc.History.Add(A);
        Assert.False(NextStart(data, pc));
        Assert.Empty(SwappedSensors.MeantForAnother(data, A));
    }

    /// <summary>The processor's graphics got the card's number for good. Its name says no model, but its readings are others.</summary>
    [Fact]
    public void AChipWithoutAModelInItsName_IsAnotherDevice_WhenItsReadingsAreOthers()
    {
        const string Core = "lhm:/gpu-amd/0/temperature/0";
        const string Spot = "lhm:/gpu-amd/0/temperature/1";
        const string Card = "AMD Radeon RX 6800";
        const string Chip = "AMD Radeon(TM) Graphics";
        static SensorNow[] Gpu(string hardware, string second) => [new(Core, "GPU Core", SensorKind.Temperature, hardware), new(Spot, second, SensorKind.Temperature, hardware)];
        var data = new SensorCustomizations();
        Start(data, _ => ["limits"], Gpu(Card, "GPU Hot Spot"));
        Assert.True(Start(data, _ => ["limits"], Gpu(Chip, "GPU VR SoC")));
        Assert.Equal((Chip, Card, false), (data.Known[Spot].Hardware, data.Swapped[Spot].Hardware, data.Swapped[Spot].Settled));
        Assert.True(data.Swapped[Core].Settled); // the same reading
        Assert.False(Start(data, _ => ["limits"], Gpu(Chip, "GPU VR SoC"))); // the next start
        Assert.False(Start(data, _ => ["limits"], Gpu("AMD", "GPU Hot Spot"))); // no driver
        Assert.False(data.Swapped[Spot].Settled);
        Start(data, _ => ["limits"], Gpu(Card, "GPU Hot Spot")); // back
        Assert.Empty(SwappedSensors.MeantForAnother(data, Spot));

        data = new SensorCustomizations(); // one card that is only named differently now and then
        Start(data, _ => ["limits"], Gpu(Card, "GPU Hot Spot"));
        foreach (var name in new[] { Chip, "AMD", Card, "AMD", Chip })
        {
            Assert.False(Start(data, _ => ["limits"], Gpu(name, "GPU Hot Spot")));
        }

        Assert.Empty(data.Swapped);
    }

    [Fact]
    public void WhatStaysOnTheOldNumber_IsLeft()
    {
        var pc = new Pc
        {
            Limits = { new AlertRule { SensorId = C }, new AlertRule { SensorId = A } },
            Rules = { new AutomationRule { Id = "r", SensorId = C }, new AutomationRule { Id = "s", SensorId = A } },
            History = { C },
        };
        SensorMove[] moves = [new(A, C, ["limits", "rule:s"])];
        SensorMove[] stranded = [new(C, C, ["limits", "rule:r"])];
        Assert.Empty(pc.Settings.LeftBy(moves[0], moves, stranded));
        Assert.Equal(["rule:r"], pc.Settings.LeftBy(stranded[0], moves, stranded)); // its limits make room, History was chosen since
        Assert.Equal(["limits", "rule:r"], pc.Settings.LeftBy(stranded[0], [], stranded).Order());
    }

    [Fact]
    public void TwoCardsThatHadOneNumber_EachTakeTheirOwn()
    {
        var pc = new Pc { Limits = { new AlertRule { SensorId = A } }, Rules = { new AutomationRule { Id = "r", SensorId = A } }, History = { A } };
        SensorMove[] moves = [new(A, B, ["limits"]), new(A, C, ["rule:r"])];
        pc.Settings.Move(moves, []);
        Assert.Equal((B, C, A), (pc.Limits[0].SensorId, pc.Rules[0].SensorId, pc.History[0]));
    }

    /// <summary>A missing sensor replaced by hand with one whose number still carries a gone sensor's limits.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ReplacingOneSensor_TakesAlongWhatHasRoom_AndTheRestWaits(bool isUndecided)
    {
        var pc = new Pc
        {
            Limits = { new AlertRule { SensorId = A, WarningAbove = 80 }, new AlertRule { SensorId = B, WarningAbove = 97 } },
            Rules = { new AutomationRule { Id = "r", SensorId = A }, new AutomationRule { Id = "s", SensorId = B } },
            History = { A },
            Own = { [A] = new SensorOverride { Name = "Chip" } },
        };
        var arrived = pc.Settings.Replace(A, B, isSameKind: true, isAlike: true, isUndecided ? ["limits", "rule:s"] : []);
        Assert.Equal(["history", "own", "rule:r"], arrived.Order());
        Assert.Equal((B, B), (pc.Rules[0].SensorId, pc.History[0]));
        Assert.Equal("Chip", pc.Own[B].Name);
        Assert.Equal(isUndecided ? [80, 97] : [97], pc.Limits.Select(l => l.WarningAbove!.Value)); // the new sensor's own stay, once they are its own
        if (!isUndecided)
        {
            return;
        }

        SensorMove[] moves = [new(B, C, ["limits", "rule:s"]), new(A, B)]; // the list, now or later
        pc.Settings.Move(moves, []);
        Assert.Equal([(B, 80), (C, 97)], pc.Limits.Select(l => (l.SensorId, l.WarningAbove!.Value)));
        Assert.Equal([B, C], pc.Rules.Select(l => l.SensorId));
    }
}
