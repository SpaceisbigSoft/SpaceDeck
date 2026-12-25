using System.Text.Json;
using SpaceDeck.Core.Cooling;
using SpaceDeck.Core.Model;
using SpaceDeck.Core.Protocol;
using SpaceDeck.Core.Screens;
using SpaceDeck.Core.Screens.Art;
using SpaceDeck.Core.Screens.Pixels;

namespace SpaceDeck.Core.Tests;

/// <summary>What decides how often, how large and whether at all a cooler's screen gets a picture.</summary>
public sealed class CoolerScreenRunTests
{
    // ---- Still by default -------------------------------------------------------------------------------------------

    [Fact]
    public void Displays_stand_still_until_the_user_chooses_motion()
    {
        Assert.Equal(ScreenMotion.Off, new CoolerScreenSettings().Motion);

        // From a version without the setting.
        var older = CoolerScreenSettings.Clean([JsonSerializer.Deserialize<CoolerScreenSettings>("""{"HardwareId":"a","Enabled":true}""")]);
        Assert.Equal(ScreenMotion.Off, older[0].Motion);

        var broken = new CoolerScreenSettings { Motion = (ScreenMotion)99 };
        broken.Normalize();
        Assert.Equal(ScreenMotion.Off, broken.Motion);
    }

    [Theory]
    [InlineData(ScreenMotion.Smooth)]
    [InlineData(ScreenMotion.Light)]
    public void A_motion_already_chosen_stays(ScreenMotion chosen)
    {
        var stored = JsonSerializer.Serialize(new CoolerScreenSettings { HardwareId = "a", Motion = chosen });
        Assert.Equal(chosen, CoolerScreenSettings.Clean([JsonSerializer.Deserialize<CoolerScreenSettings>(stored)])[0].Motion);
    }

    // ---- The cooler doesn't answer ----------------------------------------------------------------------------------

    [Fact]
    public void A_silent_cooler_needs_no_picture()
    {
        SourceStatusEntry[] old = [new("lianli", SourceStatus.Error, "The cooler stopped answering at 21:14.")];
        Assert.True(CoolerSilence.IsSilent(new CoolerRestartMessage(CoolerRestartBlock.SilentTooShort, SilentSinceUnixMs: 5), []));
        Assert.False(CoolerSilence.IsSilent(new CoolerRestartMessage(CoolerRestartBlock.Answering), old)); // the newer word counts
        Assert.True(CoolerSilence.IsSilent(null, old));
        Assert.False(CoolerSilence.IsSilent(null, []));
    }

    // ---- Room, retries, reports -------------------------------------------------------------------------------------

    private static int Rate(FrameRoom room, double milliseconds, int frames = 200)
    {
        for (var i = 0; i < frames; i++)
        {
            room.After(TimeSpan.FromMilliseconds(milliseconds));
        }

        return room.FramesPerSecond;
    }

    [Theory]
    [InlineData(30, 3.5, 30)] // the gray ring on the PC it was measured on
    [InlineData(30, 12, 20)]
    [InlineData(30, 40, 5)] // was 15: more than half a core
    [InlineData(30, 200, 1)]
    [InlineData(24, 3, 24)]
    [InlineData(10, 20, 10)]
    public void Drawing_takes_a_quarter_of_a_core_at_most(int most, double milliseconds, int expected)
    {
        var rate = Rate(new FrameRoom(most), milliseconds);
        Assert.Equal(expected, rate);
        Assert.True(rate * milliseconds <= 250);
    }

    [Fact]
    public void The_rate_comes_back_and_a_slow_start_doesnt_count()
    {
        var room = new FrameRoom(30);
        Assert.Equal(30, Rate(room, 90, 29)); // the compiler's work
        Assert.Equal(30, Rate(room, 2));
        Assert.Equal(5, Rate(room, 40));
        Assert.Equal(30, Rate(room, 2));

        Rate(room, 12);
        Assert.Equal(20, Rate(room, 9.5)); // 24 a second would take 23 %: not enough to spare
    }

    [Fact]
    public void A_failed_screen_is_tried_again_less_and_less_often()
    {
        var pause = new RetryPause();
        var now = TimeSpan.FromHours(3);
        var waits = new List<double>();
        for (var i = 0; i < 8; i++)
        {
            var wait = pause.AfterFailure(now);
            waits.Add(wait.TotalSeconds);
            now += wait + TimeSpan.FromSeconds(1);
        }

        Assert.Equal([10, 20, 40, 80, 160, 300, 300, 300], waits);
        pause.Reset();
        Assert.Equal(RetryPause.First, pause.AfterFailure(now)); // another picture was chosen
        Assert.Equal(20, pause.AfterFailure(now).TotalSeconds);
        Assert.Equal(RetryPause.First, pause.AfterFailure(now + TimeSpan.FromMinutes(10))); // it had run meanwhile
    }

    [Fact]
    public void A_busy_window_finds_one_report_the_newest()
    {
        var reports = new LatestReport();
        var seen = new List<int>();
        Assert.True(reports.Put(() => seen.Add(1)));
        Assert.False(reports.Put(() => seen.Add(2)));
        Assert.False(reports.Put(() => seen.Add(3)));
        Assert.True(reports.IsWaiting);
        reports.Run();
        reports.Run();
        Assert.Equal([3], seen);
        Assert.False(reports.IsWaiting);
        Assert.True(reports.Put(() => seen.Add(4)));
    }

    [Fact]
    public void A_picture_with_a_gif_is_looked_at_again_when_its_version_changes()
    {
        var refresh = TimeSpan.FromSeconds(2);
        var now = TimeSpan.FromMilliseconds(5300);
        var next = FramePacer.NextRefresh(now, refresh);
        Assert.Equal(TimeSpan.FromSeconds(6), next);
        var version = FramePacer.ContentVersion(7, now, refresh);
        Assert.Equal(version, FramePacer.ContentVersion(7, next - TimeSpan.FromTicks(1), refresh));
        Assert.NotEqual(version, FramePacer.ContentVersion(7, next, refresh));
    }

    [Fact]
    public void Every_display_stands_under_what_it_shows()
    {
        Assert.All(ArtDesigns.All, d => Assert.NotEqual(PumpDisplayUses.Other, PumpDisplayUses.Of(d.Id)));
        Assert.Equal(PumpDisplayUses.Other, PumpDisplayUses.Of("from-the-future"));
        Assert.Equal([0, 5], new[] { PumpDisplayUses.Cooling, PumpDisplayUses.Growing }.Select(PumpDisplayUses.PlaceOf));
        foreach (var design in ArtDesigns.All.Where(d => PumpDisplayUses.Of(d.Id) is PumpDisplayUses.Cooling or PumpDisplayUses.Loop))
        {
            var canvas = new SvgArtCanvas();
            SvgArtCanvas.DrawOn(canvas, design, ArtModel.Example);
            Assert.True(canvas.Texts.Any(t => t.Text.Contains("COOLANT", StringComparison.OrdinalIgnoreCase) || t.Text.Contains("2,910", StringComparison.Ordinal)), design.Id);
        }
    }

    // ---- Media ------------------------------------------------------------------------------------------------------

    [Fact]
    public void A_video_goes_on_after_sleep_instead_of_racing()
    {
        var due = TimeSpan.FromMinutes(1);
        Assert.Equal(TimeSpan.Zero, AnimationTimeline.LagToSkip(due - TimeSpan.FromSeconds(5), due));
        Assert.Equal(TimeSpan.Zero, AnimationTimeline.LagToSkip(due + TimeSpan.FromMilliseconds(300), due));
        Assert.Equal(TimeSpan.FromHours(8), AnimationTimeline.LagToSkip(due + TimeSpan.FromHours(8), due));
    }

    [Fact]
    public void The_cache_counts_bytes_too_and_keeps_the_newest()
    {
        Assert.Equal(0, AnimationTimeline.ClipsToDrop([10, 10, 10], 12, 100));
        Assert.Equal(2, AnimationTimeline.ClipsToDrop([60, 60, 60, 40], 12, 100));
        Assert.Equal(1, AnimationTimeline.ClipsToDrop([1, 1, 1], 2, 100));
        Assert.Equal(1, AnimationTimeline.ClipsToDrop([5, 500], 12, 100));
        Assert.Equal(0, AnimationTimeline.ClipsToDrop([], 12, 100));
        Assert.Equal(24, new AnimationClip(2, 1, [Frame(), Frame(), Frame()]).PixelBytes);

        static AnimationFrame Frame() => new(0, 0, 2, 1, new byte[8], TimeSpan.FromSeconds(1), GifDisposal.Keep);
    }

    // ---- The growing displays ---------------------------------------------------------------------------------------

    [Fact]
    public void An_alarm_shows_although_the_reading_it_grows_with_is_missing()
    {
        var target = PixelTarget.Of(ArtModel.Critical with { CpuLoad = null }, PixelGrowth.CpuLoad);
        Assert.True(target.HasReadings);
        Assert.Equal(1, target.Alarm);
        Assert.True(target.Load > 0.5);
        Assert.False(PixelTarget.Of(ArtModel.Example with { CpuLoad = null }, PixelGrowth.CpuLoad).HasReadings);
    }

    [Theory]
    [InlineData(PumpDisplayState.Warning, 0.5)]
    [InlineData(PumpDisplayState.Critical, 1)]
    public void A_coolant_alarm_shows_although_cpu_and_gpu_say_nothing(PumpDisplayState state, double alarm)
    {
        var there = ArtModel.Example.Readings;
        var coolant = there.Others.First(o => o.Part == PumpDisplayPart.Coolant) with { State = state };
        var model = ArtModel.Example with { CpuLoad = null, GpuLoad = null, Readings = there with { Main = coolant, Others = [] } };
        foreach (var growth in Enum.GetValues<PixelGrowth>())
        {
            var target = PixelTarget.Of(model, growth);
            Assert.True(target.HasReadings);
            Assert.Equal((alarm, alarm), (target.Alarm, target.Load));
        }
    }

    [Fact]
    public void A_pump_that_stopped_reporting_stands_still()
    {
        var there = ArtModel.Example.Readings;
        ArtModel With(Func<PumpDisplayValue, PumpDisplayValue?> change) => ArtModel.Example with
        {
            Readings = there with { Others = [.. there.Others.Select(o => o.Part == PumpDisplayPart.Pump ? change(o) : o).OfType<PumpDisplayValue>()] },
        };
        Assert.Equal(0, PixelTarget.Of(With(p => p with { State = PumpDisplayState.NoReading, Fraction = 0 }), default).Pump);
        Assert.Equal(0.6, PixelTarget.Of(With(_ => null), default).Pump);
        Assert.InRange(PixelTarget.Of(ArtModel.Example, default).Pump, 0.7, 0.9);
    }

    [Fact]
    public void Only_a_critical_limit_is_written_on_them()
    {
        static string Words(ArtModel model)
        {
            var canvas = new SvgArtCanvas();
            PixelAlarm.Draw(canvas, model);
            return string.Join('|', canvas.Texts.Select(t => t.Text));
        }

        Assert.Equal("GPU 91 °C", Words(ArtModel.Critical));
        Assert.Equal("", Words(ArtModel.Warning));
        Assert.Equal("", Words(ArtModel.Example));
        Assert.Equal("", Words(ArtModel.NoReadings));
    }

    /// <summary>At so many milliseconds for 480 × 480.</summary>
    private static void Run(PixelGovernor governor, double seconds, double cost)
    {
        for (var time = 0d; time < seconds; time += 1d / governor.FramesPerSecond)
        {
            var size = governor.Size;
            governor.Measured(cost * size * size / (480 * 480), size, 1d / governor.FramesPerSecond);
        }
    }

    [Fact]
    public void After_a_game_the_picture_is_whole_again_within_a_minute_or_so()
    {
        var governor = new PixelGovernor();
        Run(governor, 5, 3);
        for (var i = 0; i < 5; i++)
        {
            Run(governor, 3, 200); // short bursts: each time the rise was too early
            Assert.Equal((240, 10), (governor.Size, governor.FramesPerSecond));
            Run(governor, 25, 3);
        }

        Run(governor, 3, 200);
        Run(governor, 30, 3);
        Assert.Equal((240, 10), (governor.Size, governor.FramesPerSecond)); // it has learned to wait
        Run(governor, 45, 3);

        Assert.Equal((480, 30), (governor.Size, governor.FramesPerSecond)); // in one step, not one of eight a time
    }

    [Fact]
    public void With_fewer_frames_wanted_each_may_be_finer()
    {
        var (smooth, light) = (new PixelGovernor(), new PixelGovernor(framesPerSecond: 10));
        Run(smooth, 6, 12);
        Run(light, 15, 12);
        Assert.Equal((240, 30), (smooth.Size, smooth.FramesPerSecond));
        Assert.Equal((480, 10), (light.Size, light.FramesPerSecond));
    }
}
