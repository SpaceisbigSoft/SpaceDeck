using SpaceDeck.Core.Dashboards;
using System.Text.Json;
using SpaceDeck.Core.Layout;
using SpaceDeck.Core.Screens;

namespace SpaceDeck.Core.Tests;

public class WindowHomeTests
{
    private const string MainId = @"\\?\DISPLAY#GSM5B08#5&aaa&0&UID4352#{e6f07b5f}";
    private const string SideId = @"\\?\DISPLAY#DEL41A8#5&aaa&0&UID4357#{e6f07b5f}";

    // A 2560 × 1440 main monitor, and a 1920 × 1080 one to its right at 150 %; both with a 48 px taskbar.
    private static readonly ConnectedMonitor Main = Monitor(1, MainId, "LG", 0, 0, 2560, 1440, primary: true);
    private static readonly ConnectedMonitor Side = Monitor(2, SideId, "DELL", 2560, 0, 1920, 1080, scale: 1.5);
    private static readonly ConnectedMonitor[] Both = [Main, Side];
    private static readonly ConnectedMonitor[] OnlyMain = [Main];
    private static readonly PixelRect OnSide = new(2860, 150, 900, 600);

    private static ConnectedMonitor Monitor(
        int number, string? id, string? fingerprint, double x, double y, double width, double height, double scale = 1, bool primary = false) =>
        new($@"\\.\DISPLAY{number}", id is null ? [] : [id], fingerprint, fingerprint, new(x, y, width, height), new(x, y, width, height - 48), scale, primary);

    private static WindowSnapshot At(PixelRect rect) => new(rect, rect, false);

    private static WindowSnapshot Full(PixelRect normal, ConnectedMonitor on) => new(normal, on.Bounds, true);

    /// <summary>A window the user has put at <paramref name="now"/> with these monitors connected.</summary>
    private static WindowHome Window(IReadOnlyList<ConnectedMonitor> monitors, WindowSnapshot now)
    {
        var window = new WindowHome(null);
        Assert.Null(window.Check(monitors, now, userMoved: false, displaysChanging: false));
        Assert.NotNull(window.Home);
        return window;
    }

    // Through JSON, as the settings keep it.
    private static RememberedPlace Saved(WindowHome window) =>
        JsonSerializer.Deserialize<RememberedPlace>(JsonSerializer.Serialize(window.Home))!;

    [Fact]
    public void Remembers_MonitorAndPlace_IndependentOfScaling()
    {
        var home = Window(Both, At(OnSide)).Home!;

        Assert.Equal(SideId, home.Monitor.Id);
        Assert.Equal((200, 100, 600, 400), (home.X, home.Y, home.Width, home.Height));
        Assert.False(home.Maximized);
    }

    [Fact]
    public void MonitorOff_WindowsMovedTheWindow_ItStaysAndReturns()
    {
        var window = Window(Both, At(OnSide));
        var home = window.Home;
        var parked = At(new PixelRect(700, 300, 600, 400));

        Assert.Null(window.Check(OnlyMain, parked, false, true)); // it can be seen: not moved again
        Assert.Null(window.Check(OnlyMain, parked, false, false));
        Assert.Equal(home, window.Home);

        var back = window.Check(Both, parked, false, true)!;
        Assert.Equal((OnSide, false, Side), (back.Normal, back.Maximized, back.Monitor));
        Assert.Equal(home, window.Home);
    }

    [Fact]
    public void MonitorOff_WindowLeftOffScreen_GoesToTheMainMonitor()
    {
        var window = Window(Both, At(OnSide));

        var target = window.Check(OnlyMain, At(OnSide), false, true)!;

        Assert.Equal(Main, target.Monitor);
        Assert.Equal(new PixelRect(200, 100, 600, 400), target.Normal); // same size to the eye: 100 % there
        Assert.Equal(OnSide, window.Check(Both, At(target.Normal), false, true)!.Normal);
    }

    [Fact]
    public void WindowsPutItBackItself_NothingToDo()
    {
        var window = Window(Both, At(OnSide));
        window.Check(OnlyMain, At(new PixelRect(700, 300, 600, 400)), false, true);

        Assert.Null(window.Check(Both, At(OnSide), false, true));
    }

    [Fact]
    public void UserMovedItMeanwhile_ItStaysWhereTheUserPutIt()
    {
        var window = Window(Both, At(OnSide));
        window.Check(OnlyMain, At(new PixelRect(700, 300, 600, 400)), false, true);
        var chosen = At(new PixelRect(50, 60, 600, 400));

        Assert.Null(window.Check(OnlyMain, chosen, userMoved: true, displaysChanging: false));
        Assert.Equal(MainId, window.Home!.Monitor.Id);
        Assert.Null(window.Check(Both, chosen, false, true));
        Assert.Equal((50, 60), (window.Home!.X, window.Home.Y));
    }

    [Fact]
    public void MovedWithTheKeyboard_CountsOnceDisplaysAreQuiet()
    {
        var window = Window(Both, At(OnSide));
        var chosen = At(new PixelRect(0, 0, 1280, 1392)); // Win + Left

        Assert.Null(window.Check(Both, chosen, userMoved: false, displaysChanging: false));
        Assert.Equal(MainId, window.Home!.Monitor.Id);
    }

    [Fact]
    public void DraggedRightAfterADisplayChange_TheUserWins()
    {
        var window = Window(Both, At(OnSide));
        var chosen = At(new PixelRect(100, 100, 600, 400));

        Assert.Null(window.Check(OnlyMain, chosen, userMoved: true, displaysChanging: true));
        Assert.Equal(MainId, window.Home!.Monitor.Id);
    }

    [Fact]
    public void WindowsShufflesLate_IsPutRight_ButNotForever()
    {
        var window = Window(Both, At(OnSide));
        window.Check([Main, Side with { Bounds = new(2560, 200, 1920, 1080), WorkArea = new(2560, 200, 1920, 1032) }], At(OnSide), false, true);
        window.Check(Both, At(OnSide), false, true);
        var home = window.Home;
        var late = At(new PixelRect(700, 300, 600, 400));

        Assert.Equal(OnSide, window.Check(Both, late, false, true)!.Normal);
        Assert.Equal(OnSide, window.Check(Both, late, false, true)!.Normal);
        Assert.Null(window.Check(Both, late, false, true));
        Assert.Null(window.Check(Both, late, false, false));
        Assert.Equal(home, window.Home); // and that place was never the user's choice
    }

    [Fact]
    public void ResizedWhileItsMonitorIsAway_StillReturns()
    {
        var window = Window(Both, At(OnSide));
        window.Check(OnlyMain, At(new PixelRect(700, 300, 600, 400)), false, true);

        window.Check(OnlyMain, At(new PixelRect(700, 300, 800, 500)), userMoved: true, displaysChanging: false);

        Assert.Equal(OnSide, window.Check(Both, At(new PixelRect(700, 300, 800, 500)), false, true)!.Normal);
    }

    [Fact]
    public void FullScreen_ReturnsFullScreen()
    {
        var window = Window(Both, Full(OnSide, Side));
        var parked = Full(new PixelRect(700, 300, 600, 400), Main);
        Assert.Null(window.Check(OnlyMain, parked, false, true));

        var back = window.Check(Both, parked, false, true)!;

        Assert.True(back.Maximized);
        Assert.Equal((OnSide, Side), (back.Normal, back.Monitor));
        Assert.Null(window.Check(Both, Full(OnSide, Side), false, true));
    }

    [Fact]
    public void FullScreenLeftWhileItsMonitorIsAway_ReturnsAsAWindow()
    {
        var window = Window(Both, Full(OnSide, Side));
        var normal = new PixelRect(700, 300, 600, 400);
        window.Check(OnlyMain, Full(normal, Main), false, true);
        Assert.Null(window.Check(OnlyMain, At(normal), false, false)); // F11

        var back = window.Check(Both, At(normal), false, true)!;

        Assert.Equal((OnSide, false), (back.Normal, back.Maximized));
    }

    [Fact]
    public void FullScreenWithItsNormalPlaceOnAnotherMonitor_IsRememberedWhereItShows()
    {
        var home = Window(Both, Full(new PixelRect(100, 100, 800, 600), Side)).Home;

        var target = new WindowHome(home).Start(Both)!;

        Assert.Equal(Side, target.Monitor);
        Assert.True(target.Normal.X >= Side.Bounds.X && target.Normal.Right <= Side.Bounds.Right);
    }

    [Fact]
    public void Minimized_IsLeftAloneUntilRestored()
    {
        var window = Window(Both, At(OnSide));
        var away = new WindowSnapshot(new(-32000, -32000, 160, 28), new(-32000, -32000, 160, 28), false, Minimized: true);

        Assert.Null(window.Check(OnlyMain, away, false, true));
        Assert.Null(window.Check(Both, away, false, true));
        Assert.Equal(SideId, window.Home!.Monitor.Id);
        Assert.Null(window.Check(Both, At(OnSide), false, false));

        window.Check(OnlyMain, away, false, true);
        Assert.Equal(Main, window.Check(OnlyMain, At(OnSide), false, false)!.Monitor); // restored off-screen
    }

    [Fact]
    public void DisplaysRenumbered_AndRearranged_TheWindowFollowsItsMonitor()
    {
        var place = Saved(Window(Both, At(OnSide)));
        ConnectedMonitor[] now =
        [
            Monitor(1, SideId, "DELL", -1920, 0, 1920, 1080, scale: 1.5),
            Monitor(2, MainId, "LG", 0, 0, 2560, 1440, primary: true),
        ];

        var target = new WindowHome(place).Start(now)!;

        Assert.Equal(SideId, target.Monitor.Ids[0]);
        Assert.Equal(new PixelRect(-1620, 150, 900, 600), target.Normal);
    }

    [Fact]
    public void MonitorOnAnotherConnection_IsFoundByItsFingerprint()
    {
        var place = Saved(Window(Both, At(OnSide)));
        ConnectedMonitor[] now = [Main, Side with { Ids = [@"\\?\DISPLAY#DEL41A8#5&bbb&0&UID9999#{e6f07b5f}"] }];

        Assert.Equal(OnSide, new WindowHome(place).Start(now)!.Normal);
    }

    [Fact]
    public void AnotherMonitorInTheSamePlace_IsNotTheRememberedOne()
    {
        var place = Saved(Window(Both, At(OnSide)));
        var other = Monitor(2, @"\\?\DISPLAY#AUS27A2#5&aaa&0&UID4357#{e6f07b5f}", "ASUS", 2560, 0, 1920, 1080, scale: 1.5);

        Assert.Null(MonitorMatch.Find(place.Monitor, [Main, other]));

        // The window still opens there, since that spot can be seen; the old monitor isn't forgotten by opening.
        var window = new WindowHome(place);
        Assert.Equal((OnSide, other), (window.Start([Main, other])!.Normal, window.Start([Main, other])!.Monitor));
        Assert.Equal(SideId, window.Home!.Monitor.Id);
    }

    [Fact]
    public void IdenticalMonitors_AreToldApartByConnection()
    {
        var twin1 = Monitor(1, "path-1", "SAME", 0, 0, 1920, 1080, primary: true);
        var twin2 = Monitor(2, "path-2", "SAME", 1920, 0, 1920, 1080);
        var place = Saved(Window([twin1, twin2], At(new PixelRect(2000, 100, 800, 600))));

        Assert.Null(place.Monitor.Fingerprint);
        Assert.Equal(twin2, MonitorMatch.Find(place.Monitor, [twin1, twin2]));
        Assert.Null(MonitorMatch.Find(place.Monitor, [twin1])); // the other one isn't it
    }

    [Fact]
    public void WithoutIdentities_PlaceAndSizeDecide()
    {
        var main = Monitor(1, null, null, 0, 0, 2560, 1440, primary: true);
        var side = Monitor(2, null, null, 2560, 0, 1920, 1080);
        var place = Saved(Window([main, side], At(new PixelRect(2700, 100, 800, 600))));
        var renumbered = side with { DeviceName = @"\\.\DISPLAY7" };

        Assert.Equal(renumbered, MonitorMatch.Find(place.Monitor, [main, renumbered]));
        Assert.Null(MonitorMatch.Find(place.Monitor, [main, side with { Bounds = new(2560, 0, 1280, 1024) }]));
        Assert.Equal(Side, MonitorMatch.Find(place.Monitor, [Main, Side])); // identities came later
    }

    [Fact]
    public void DuplicatedDisplays_CountAsEitherMonitor()
    {
        var place = Saved(Window(Both, At(OnSide)));
        var both = Main with { Ids = [MainId, SideId] };

        Assert.Equal(both, MonitorMatch.Find(place.Monitor, [both]));
    }

    [Fact]
    public void OpeningWithoutItsMonitor_ThenItComesBack()
    {
        var window = new WindowHome(Saved(Window(Both, Full(OnSide, Side))));

        var target = window.Start(OnlyMain)!;
        Assert.Equal((Main, true), (target.Monitor, target.Maximized));
        Assert.Null(window.Check(OnlyMain, Full(target.Normal, Main), false, true));
        Assert.Equal(SideId, window.Home!.Monitor.Id);

        Assert.Equal((OnSide, Side), (window.Check(Both, Full(target.Normal, Main), false, true)!.Normal, Side));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(1.25)]
    [InlineData(1.5)]
    [InlineData(1.75)]
    public void ManyRestarts_NeverGrowShrinkOrDrift(double scale)
    {
        var side = Side with { Scale = scale };
        var place = Window([Main, side], At(new PixelRect(2911, 153, 907, 601))).Home!;
        for (var i = 0; i < 50; i++)
        {
            var window = new WindowHome(place);
            var target = window.Start([Main, side])!;
            Assert.Equal(new PixelRect(2911, 153, 907, 601), target.Normal);
            window.Check([Main, side], At(target.Normal), false, true);
            window.Check([Main, side], At(target.Normal), false, false);
            place = Saved(window);
        }
    }

    [Fact]
    public void ManyUnplugs_NeverGrowShrinkOrDrift()
    {
        var window = Window(Both, At(OnSide));
        var at = OnSide;
        for (var i = 0; i < 50; i++)
        {
            at = window.Check(OnlyMain, At(at), false, true)!.Normal;
            window.Moved(OnlyMain, At(at));
            at = window.Check(Both, At(at), false, true)!.Normal;
            window.Moved(Both, At(at));
            Assert.Equal(OnSide, at);
        }
    }

    [Fact]
    public void ScalingChanged_KeepsTheLogicalSize_AndComesBackExactly()
    {
        var window = Window(Both, At(OnSide));
        ConnectedMonitor[] at100 = [Main, Side with { Scale = 1 }];

        var smaller = window.Check(at100, At(OnSide), false, true)!.Normal;
        Assert.Equal(new PixelRect(2760, 100, 600, 400), smaller);
        Assert.Equal(OnSide, window.Check(Both, At(smaller), false, true)!.Normal);
    }

    [Fact]
    public void SmallerResolution_PullsTheWindowInside_WithoutForgettingItsPlace()
    {
        var corner = new PixelRect(3580, 432, 900, 600); // bottom right of the 1920 × 1032 work area
        var window = Window(Both, At(corner));
        ConnectedMonitor[] low = [Main, Side with { Bounds = new(2560, 0, 1280, 720), WorkArea = new(2560, 0, 1280, 672) }];

        var target = window.Check(low, At(corner), false, true)!.Normal;

        Assert.Equal(new PixelRect(2940, 72, 900, 600), target);
        Assert.Equal(corner, window.Check(Both, At(target), false, true)!.Normal);
    }

    [Fact]
    public void AWindowTheUserLeftHalfOffScreen_OpensThereAgain()
    {
        var half = new PixelRect(-400, 1200, 900, 600);
        var place = Saved(Window(Both, At(half)));

        Assert.Equal(half, new WindowHome(place).Start(Both)!.Normal);
    }

    [Fact]
    public void EveryTarget_ShowsOnAMonitor_WhateverChanged()
    {
        ConnectedMonitor[][] sets =
        [
            Both, OnlyMain, [Side with { Bounds = new(0, 0, 1920, 1080), WorkArea = new(0, 0, 1920, 1032), IsPrimary = true }],
            [Monitor(9, null, null, 0, 0, 1024, 768, primary: true)],
            [Main, Side with { Bounds = new(-1080, -400, 1080, 1920), WorkArea = new(-1080, -400, 1080, 1872), Scale = 2 }],
            [Main, Monitor(3, "path-3", "TV", 0, -2160, 3840, 2160, scale: 3)],
        ];
        PixelRect[] places = [OnSide, new(-500, -700, 700, 720), new(2300, 1300, 400, 300), new(0, 0, 2560, 1392), new(4300, 900, 600, 400)];
        foreach (var before in sets)
        {
            foreach (var place in places)
            {
                var saved = Saved(Window(before, At(place)));
                foreach (var after in sets)
                {
                    var areas = after.Select(m => m.WorkArea).ToList();
                    Assert.True(WindowPlacementRules.IsOnAMonitor(new WindowHome(saved).Start(after)!.Normal, areas));

                    var window = new WindowHome(saved);
                    window.Start(before);
                    var moved = window.Check(after, At(place), false, true)?.Normal ?? place;
                    Assert.True(WindowPlacementRules.IsOnAMonitor(moved, areas) || MonitorMatch.SameSet(before, after));
                    Assert.Equal(saved, window.Home);
                }
            }
        }
    }

    [Fact]
    public void NoMonitorAtAll_ChangesNothing()
    {
        var window = Window(Both, At(OnSide));

        Assert.Null(window.Check([], At(new PixelRect(0, 0, 100, 100)), false, true));
        Assert.Null(window.Check(Both, At(OnSide), false, true));
        Assert.Null(new WindowHome(window.Home).Start([]));
    }

    [Fact]
    public void AMovedTaskbar_IsNoDisplayChange() =>
        Assert.True(MonitorMatch.SameSet(Both, [Side, Main with { WorkArea = Main.Bounds }]));

    [Theory]
    [InlineData("""{ "Monitor": null, "Width": 100, "Height": 100 }""")]
    [InlineData("""{ "Monitor": { "Width": 1920, "Height": 1080, "Scale": 0 }, "Width": 100, "Height": 100 }""")]
    [InlineData("""{ "Monitor": { "Width": 1920, "Height": 1080 }, "Width": -5, "Height": 100 }""")]
    [InlineData("""{ "Monitor": { "Width": 1920, "Height": 1080 }, "X": 1e300, "Width": 100, "Height": 100 }""")]
    [InlineData("{}")]
    public void ADamagedPlace_IsIgnored(string json)
    {
        var place = JsonSerializer.Deserialize<RememberedPlace>(json)!;

        Assert.False(place.IsUsable);
        Assert.Null(new WindowHome(place).Start(Both));
    }

    [Fact]
    public void AnOlderVersionMovedTheWindow_ItsPositionWins()
    {
        var place = Window(Both, At(OnSide)).Home!;
        var old = place.ToWindowUnits();

        Assert.Equal(OnSide.X / 1.5, old.X, 6);
        Assert.True(place.Agrees(old, false));
        Assert.False(place.Agrees(old with { X = 100 }, false));
        Assert.False(place.Agrees(old, true));
    }

    // ── Sidebar ─────────────────────────────────────────────────────────

    [Fact]
    public void Sidebar_OldSetting_IsTrustedOnce_ThenFollowsTheMonitor()
    {
        var first = SidebarMonitor.Resolve(@"\\.\DISPLAY2", null, Both);
        Assert.Equal((Side, true, SideId), (first.Monitor, first.IsChosen, first.Identity!.Id));

        var side = Side with { DeviceName = @"\\.\DISPLAY1" };
        var second = SidebarMonitor.Resolve(first.DeviceName, first.Identity, [Main with { DeviceName = @"\\.\DISPLAY2" }, side]);
        Assert.Equal((side, @"\\.\DISPLAY1"), (second.Monitor, second.DeviceName));
        Assert.Equal(second.DeviceName, second.Identity!.DeviceName);
    }

    [Fact]
    public void Sidebar_MonitorAway_UsesTheMainOne_AndKeepsTheChoice()
    {
        var chosen = SidebarMonitor.Resolve(@"\\.\DISPLAY2", null, Both);

        // Windows gave the freed name to the monitor that is left.
        var away = SidebarMonitor.Resolve(chosen.DeviceName, chosen.Identity, [Main with { DeviceName = @"\\.\DISPLAY2" }]);
        Assert.False(away.IsChosen);
        Assert.Equal((MainId, chosen.DeviceName, chosen.Identity), (away.Monitor!.Ids[0], away.DeviceName, away.Identity));

        Assert.Equal(Side, SidebarMonitor.Resolve(away.DeviceName, away.Identity, Both).Monitor);
    }

    [Fact]
    public void Sidebar_NothingChosen_IsAlwaysTheMainMonitor()
    {
        var choice = SidebarMonitor.Resolve(null, null, Both);

        Assert.Equal((Main, null, null), (choice.Monitor, choice.DeviceName, choice.Identity));
        Assert.Null(SidebarMonitor.Resolve(null, null, []).Monitor);
    }

    [Fact]
    public void Sidebar_ChosenAgainByAnOlderVersion_DropsTheOldIdentity()
    {
        var chosen = SidebarMonitor.Resolve(@"\\.\DISPLAY2", null, Both);

        Assert.Equal(Main, SidebarMonitor.Resolve(@"\\.\DISPLAY1", chosen.Identity, Both).Monitor);
    }

    [Fact]
    public void Sidebar_RemoteSessionWithoutIdentities_DoesNotEraseTheIdentity()
    {
        var chosen = SidebarMonitor.Resolve(@"\\.\DISPLAY2", null, Both);

        var remote = SidebarMonitor.Resolve(chosen.DeviceName, chosen.Identity, [Side with { Ids = [], Fingerprint = null, DeviceName = @"\\.\DISPLAY9" }]);

        Assert.True(remote.IsChosen);
        Assert.Equal((chosen.DeviceName, chosen.Identity), (remote.DeviceName, remote.Identity));
    }

    // ── List ────────────────────────────────────────────────────────────

    [Fact]
    public void List_SaysWhichMonitor_AndWhetherItIsConnected()
    {
        var place = Window(Both, At(OnSide)).Home;

        Assert.Equal(new PlacedWindow("a", "Games", true, "DELL", true), PlacedWindows.Describe("a", "Games", true, place, Both));
        Assert.Equal(new PlacedWindow("a", "Games", true, "DELL", false), PlacedWindows.Describe("a", "Games", true, place, OnlyMain));
        Assert.Equal(new PlacedWindow("a", "Games", false, null, false), PlacedWindows.Describe("a", "Games", false, null, Both));
    }

    [Fact]
    public void List_NamesMonitorsWithoutANameOrWithTheSameOneByNumber()
    {
        var unnamed = Side with { Name = null };
        var place = Window([Main, unnamed], At(OnSide)).Home;
        Assert.Equal("Display 2", PlacedWindows.Describe("a", "", true, place, [Main, unnamed]).MonitorLabel);

        ConnectedMonitor[] same = [Main with { Name = "DELL" }, Side];
        Assert.Equal("DELL (Display 2)", PlacedWindows.Describe("a", "", true, Window(same, At(OnSide)).Home, same).MonitorLabel);
    }

    [Fact]
    public void Fingerprint_IsOnlyForAnEdid_AndDiffersBySerial()
    {
        var edid = new byte[256];
        byte[] header = [0, 255, 255, 255, 255, 255, 255, 0, 0x06, 0xB3, 0xA2, 0x27, 1, 0, 0, 0];
        header.CopyTo(edid, 0);
        var first = MonitorMatch.Fingerprint(edid);
        edid[12] = 2;

        Assert.Equal(16, first!.Length);
        Assert.NotEqual(first, MonitorMatch.Fingerprint(edid));
        Assert.Null(MonitorMatch.Fingerprint(new byte[128]));
        Assert.Null(MonitorMatch.Fingerprint([]));
    }

    [Fact]
    public void ALayoutForASmallMonitor_OpensFullScreenOnIt()
    {
        var small = Monitor(3, SideId, "Small", -1920, 200, 1920, 480, scale: 1.25);
        var place = PlacedWindows.FullScreenFor(new DashboardScreen { Width = 1920, Height = 480 }, [Main, small])!;
        Assert.True(place.IsUsable && place.Maximized);
        var target = new WindowHome(place).Start([Main, small])!;
        Assert.Equal(("Small", true, small.Bounds), (target.Monitor.Name, target.Maximized, target.Normal));

        Assert.Null(PlacedWindows.FullScreenFor(new DashboardScreen { Width = 480, Height = 1920 }, [Main, small])); // no such monitor
        Assert.Null(PlacedWindows.FullScreenFor(new DashboardScreen(), [Main, small])); // a cooler's screen
        Assert.Null(PlacedWindows.FullScreenFor(null, [Main, small]));
    }
}
