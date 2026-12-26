using SpaceDeck.Core.Dashboards;

namespace SpaceDeck.Core.Tests;

public class LayoutHistoryTests
{
    private readonly ManualTime _time = new();
    private readonly LayoutHistory _history;
    private Dictionary<string, string> _state = new() { ["main"] = "0", ["side"] = "s" };

    public LayoutHistoryTests()
    {
        _history = new LayoutHistory(_time);
        _history.Track(_state);
    }

    [Fact]
    public void UndoAndRedo_GoBackAndForth_WithTheChangesName()
    {
        Change("remove GPU power", "1");
        Change("add clock", "2");

        Assert.Equal("add clock", _history.UndoName);
        Undo();
        Assert.Equal("1", _state["main"]);
        Assert.Equal("remove GPU power", _history.UndoName);
        Assert.Equal("add clock", _history.RedoName);
        Undo();
        Assert.Equal("0", _state["main"]);
        Assert.Null(_history.UndoName);
        Assert.False(_history.Undo(_ => true));

        Assert.True(_history.Redo(Apply));
        Assert.Equal("1", _state["main"]);
        Change("move clock", "3");
        Assert.Null(_history.RedoName); // a new change ends the redo line
        Assert.Equal("s", _state["side"]);
    }

    [Fact]
    public void ADeletedTile_ComesBackExactly()
    {
        var doc = new DashboardDocument { Id = "main", Name = "Main", MoveGroups = false };
        doc.Tiles.Add(new TileSpec
        {
            Type = WidgetType.Section,
            Section = "gpu",
            Hardware = "/gpu-nvidia/0",
            Title = "",
            Rows = ["temp", "fans"],
            Labels = new() { ["Fan 1"] = "Front_fan \u00e4" },
            HiddenRows = ["Hot spot"],
            BarRows = ["Load"],
            BarNumberRows = [],
            BarStyle = "steps5",
            NearMax = "top",
            NearMaxWarn = 70,
            TextColor = "own",
            TextAccent = 3,
            ScaleMax = 0.1 + 0.2,
            Metric = "percent",
            OtherKeys = new() { ["newKey"] = System.Text.Json.JsonDocument.Parse("""{ "a": [1, null] }""").RootElement },
        });
        var before = DashboardRepository.Serialize(doc);
        var history = new LayoutHistory(_time);
        history.Track(new Dictionary<string, string> { ["main"] = before });
        doc.Tiles.Clear();
        history.Record("remove GPU", new Dictionary<string, string> { ["main"] = DashboardRepository.Serialize(doc) });

        string? restored = null;
        history.Undo(changes =>
        {
            restored = Assert.Single(changes).After;
            return true;
        });

        Assert.Equal(before, restored);
        Assert.Equal(before, DashboardRepository.Serialize(DashboardRepository.FromSnapshot(restored!)));
    }

    [Fact]
    public void DeletingADashboard_IsOneStep_WithTheTabsThatMovedUp()
    {
        _state = new() { ["side"] = "s, first tab" };
        _history.Record("delete dashboard Main", _state);

        Undo();
        Assert.Equal(new Dictionary<string, string> { ["main"] = "0", ["side"] = "s" }, _state);
        _history.Redo(Apply);
        Assert.Equal(new Dictionary<string, string> { ["side"] = "s, first tab" }, _state);
    }

    [Fact]
    public void FastRepeats_AreOneStep()
    {
        Change("move clock", "1", "move a");
        _time.Advance(TimeSpan.FromMilliseconds(900));
        Change("move clock", "2", "move a");
        _time.Advance(TimeSpan.FromMilliseconds(900)); // counted from the last one
        Change("move clock", "3", "move a");
        Assert.Equal(1, _history.UndoCount);

        Change("move fans", "4", "move b"); // another tile
        _time.Advance(TimeSpan.FromMilliseconds(1100));
        Change("move fans", "5", "move b"); // too late
        Assert.Equal(3, _history.UndoCount);

        Undo();
        Undo();
        Undo();
        Assert.Equal("0", _state["main"]);
    }

    [Fact]
    public void FastRepeats_ThatEndWhereTheyBegan_LeaveNoStep()
    {
        Change("move clock", "1", "move a");
        Change("move clock", "0", "move a");
        Assert.Null(_history.UndoName);
    }

    [Fact]
    public void ARepeat_NeverJoinsAStepBeforeDoneOrAnUndo()
    {
        Change("move clock", "1", "move a");
        _history.BeginEdit();
        Change("move clock", "2", "move a");
        Assert.Equal(2, _history.UndoCount);
        Undo();
        Change("move clock", "3", "move a");
        Assert.Equal(2, _history.UndoCount);
    }

    [Fact]
    public void KeepsAHundredSteps_AndNoStepWithoutAChange()
    {
        for (var i = 1; i <= 120; i++)
        {
            Change($"step {i}", $"v{i}");
        }

        Assert.False(_history.Record("nothing", _state));
        Assert.Equal(LayoutHistory.MaxSteps, _history.UndoCount);
        while (_history.UndoName is not null)
        {
            Undo();
        }

        Assert.Equal("v20", _state["main"]);
    }

    [Fact]
    public void Discard_GoesBackToWhereEditingBegan_AndCanBeUndone()
    {
        Change("add clock", "before");
        _history.BeginEdit();
        Assert.False(_history.HasEditChanges);
        for (var i = 0; i < 150; i++) // more than the steps kept
        {
            Change($"step {i}", $"v{i}");
        }

        Assert.True(_history.HasEditChanges);
        Apply(_history.ChangesToEditStart());
        _history.Record("discard changes", _state);
        Assert.Equal("before", _state["main"]);
        Assert.False(_history.HasEditChanges);

        Undo();
        Assert.Equal("v149", _state["main"]);
        _history.EndEdit();
        Assert.Empty(_history.ChangesToEditStart());
    }

    [Fact]
    public void ADashboardMadeByTheApp_IsNoStep_AndSurvivesDiscard()
    {
        _history.BeginEdit();
        Change("add clock", "1");
        _state["cooler"] = "c";
        _history.Track(_state);
        Assert.Equal("add clock", _history.UndoName);

        Apply(_history.ChangesToEditStart());
        Assert.Equal("0", _state["main"]);
        Assert.Equal("c", _state["cooler"]);
    }

    [Fact]
    public void AStepThatCouldntBeApplied_Stays()
    {
        Change("add dashboard Gaming", "1");
        Assert.False(_history.Undo(_ => false));
        Assert.Equal("add dashboard Gaming", _history.UndoName);
        Assert.Null(_history.RedoName);
    }

    [Fact]
    public void AReplacedSensor_IsAStep()
    {
        Change("add GPU Core", "old 1");
        Change(LayoutStepNames.ReplaceSensor("GPU Core"), "new 1");
        Change("resize GPU Core", "new 2");

        Undo();
        Assert.Equal("replace sensor with GPU Core", _history.UndoName);
        Undo();
        Assert.Equal("old 1", _state["main"]);
        Assert.True(_history.Redo(Apply));
        Assert.Equal("new 1", _state["main"]);
    }

    [Theory]
    [InlineData(1, "RTX 4070", "set GPU to RTX 4070")]
    [InlineData(5, "RTX 4070", "set 5 tiles to RTX 4070")]
    [InlineData(1, null, "set GPU to automatic")]
    public void StepsNameTheDevice(int count, string? device, string expected) =>
        Assert.Equal(expected, LayoutStepNames.SetDevice("GPU", count, device));

    [Theory]
    [InlineData(WidgetType.BigNumber, "GPU power", "GPU power")]
    [InlineData(WidgetType.Clock, "", "clock")]
    [InlineData(WidgetType.Label, "", "Two words")]
    [InlineData(WidgetType.BigNumber, "A very long heading that goes on and on without end", "A very long heading that goes on and on…")]
    public void StepsNameTheTile(WidgetType type, string heading, string expected) =>
        Assert.Equal(expected, LayoutStepNames.OfTile(new TileSpec { Type = type, Text = "Two\r\n words" }, heading));

    private void Change(string name, string text, string? repeatKey = null)
    {
        _state["main"] = text;
        _history.Record(name, _state, repeatKey);
    }

    private void Undo() => Assert.True(_history.Undo(Apply));

    private bool Apply(IReadOnlyList<LayoutChange> changes)
    {
        foreach (var change in changes)
        {
            Assert.Equal(change.Before, _state.GetValueOrDefault(change.Id));
            if (change.After is null)
            {
                _state.Remove(change.Id);
            }
            else
            {
                _state[change.Id] = change.After;
            }
        }

        return true;
    }

    private sealed class ManualTime : TimeProvider
    {
        private long _now;

        public override long TimestampFrequency => TimeSpan.TicksPerSecond;

        public override long GetTimestamp() => _now;

        public void Advance(TimeSpan by) => _now += by.Ticks;
    }
}
