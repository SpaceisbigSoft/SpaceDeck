using System.Globalization;
using SpaceDeck.Core.Cooling;
using SpaceDeck.Core.Formatting;
using SpaceDeck.Core.Model;
using SpaceDeck.Core.PluginPipe;
using SpaceDeck.Core.Protocol;

namespace SpaceDeck.Core.Tests;

/// <summary>When the cooler's USB connection may be restarted, and what the user reads about it.</summary>
public class CoolerRestartTests
{
    private const long Now = 1_766_000_000_000;
    private const long Minute = 60_000;

    /// <summary>A hung cooler with everything else in order: the only case that is allowed.</summary>
    private static readonly CoolerRestartFacts Fine = new(1, PluginDeviceState.NotAnswering, TimeSpan.FromMinutes(5), true, 1,
        new PumpCheck(2910, 2880, true), 41, Running: false, [], Now, UptimeMs: 100L * 24 * 60 * Minute, CanRecord: true);

    private static CoolerRestartBlock Block(CoolerRestartFacts facts) => CoolerRestartRules.Decide(facts).Block;

    [Fact]
    public void AllChecksHold_Allowed() => Assert.Equal(new CoolerRestartDecision(CoolerRestartBlock.None), CoolerRestartRules.Decide(Fine));

    [Fact]
    public void EachCheck_BlocksOnItsOwn()
    {
        // 1. Exactly one supported cooler, which Windows lists exactly once.
        Assert.Equal(CoolerRestartBlock.NoCooler, Block(Fine with { Coolers = 0 }));
        Assert.Equal(CoolerRestartBlock.SeveralCoolers, Block(Fine with { Coolers = 2 }));
        Assert.Equal(CoolerRestartBlock.SeveralCoolers, Block(Fine with { UsbDevices = 2 }));
        Assert.Equal(CoolerRestartBlock.NotSeenByWindows, Block(Fine with { UsbDevices = 0 }));
        Assert.Equal(CoolerRestartBlock.NotSeenByWindows, Block(Fine with { State = PluginDeviceState.Missing }));
        Assert.Equal(CoolerRestartBlock.Unsupported, Block(Fine with { IsSupported = false }));

        // 2. Reported as not answering for two minutes.
        Assert.Equal(CoolerRestartBlock.Answering, Block(Fine with { State = PluginDeviceState.Ok }));
        Assert.Equal(CoolerRestartBlock.Answering, Block(Fine with { State = PluginDeviceState.Recovering }));
        Assert.Equal(CoolerRestartBlock.SilentTooShort, Block(Fine with { SilentFor = TimeSpan.FromSeconds(119) }));

        // 3. The pump.
        Assert.Equal(CoolerRestartBlock.PumpNoReading, Block(Fine with { Pump = default }));
        Assert.Equal(CoolerRestartBlock.PumpSlow, Block(Fine with { Pump = new PumpCheck(1499, 1499, true) }));
        Assert.Equal(CoolerRestartBlock.PumpSlow, Block(Fine with { Pump = new PumpCheck(float.NaN, 2900, true) }));
        Assert.Equal(CoolerRestartBlock.PumpNotSteady, Block(Fine with { Pump = new PumpCheck(2910, 1400, true) }));
        Assert.Equal(CoolerRestartBlock.PumpNotSteady, Block(Fine with { Pump = new PumpCheck(2910, 2880, false) }));

        // 4. The CPU.
        Assert.Equal(CoolerRestartBlock.CpuNoReading, Block(Fine with { CpuCelsius = null }));
        Assert.Equal(CoolerRestartBlock.CpuHot, Block(Fine with { CpuCelsius = 70 }));

        // 6. The limits, and one at a time.
        Assert.Equal(CoolerRestartBlock.Running, Block(Fine with { Running = true }));
        Assert.Equal(CoolerRestartBlock.CannotRecord, Block(Fine with { CanRecord = false }));
        Assert.Equal(CoolerRestartBlock.CannotReadTimes, Block(Fine with { CanRecord = false, IsUnread = true }));
    }

    [Fact]
    public void AtTheLimits_Allowed() =>
        Assert.Equal(CoolerRestartBlock.None, Block(Fine with { SilentFor = TimeSpan.FromMinutes(2), Pump = new PumpCheck(1500, 1500, true), CpuCelsius = 69.9f }));

    [Fact]
    public void OnceInTenMinutes()
    {
        Assert.Equal(new CoolerRestartDecision(CoolerRestartBlock.TooSoon, Now + Minute), CoolerRestartRules.Decide(Fine with { RestartsUnixMs = [Now - (9 * Minute)] }));
        Assert.Equal(CoolerRestartBlock.None, Block(Fine with { RestartsUnixMs = [Now - (10 * Minute)] }));
    }

    [Fact]
    public void AFourthHangInADay_CanBeRestarted() =>
        Assert.Equal(CoolerRestartBlock.None, Block(Fine with { RestartsUnixMs = [Now - (18 * 60 * Minute), Now - (16 * 60 * Minute), Now - (8 * 60 * Minute)] }));

    [Fact]
    public void TenInADay()
    {
        long[] ten = [Now - (23 * 60 * Minute), .. Enumerable.Range(1, CoolerRestartRules.PerDay - 1).Reverse().Select(h => Now - (h * 60 * Minute))];
        Assert.Equal(new CoolerRestartDecision(CoolerRestartBlock.TooManyToday, Now + (60 * Minute)), CoolerRestartRules.Decide(Fine with { RestartsUnixMs = ten }));
        Assert.Equal(CoolerRestartBlock.None, Block(Fine with { RestartsUnixMs = [Now - (24 * 60 * Minute), .. ten[1..]] }));
    }

    [Fact]
    public void AClockSetBack_DoesntOpenTheWay() =>
        Assert.Equal(CoolerRestartBlock.TooSoon, Block(Fine with { RestartsUnixMs = [Now + (600 * Minute)] }));

    [Fact]
    public void AfterThePcStarted_TenMinutesFromThere()
    {
        var facts = Fine with { UptimeMs = 4 * Minute, RestartsUnixMs = [Now - (300 * 24 * 60 * Minute)] };
        Assert.Equal(new CoolerRestartDecision(CoolerRestartBlock.PcJustStarted, Now + (6 * Minute)), CoolerRestartRules.Decide(facts));
        Assert.Equal(CoolerRestartBlock.TooSoon, Block(facts with { RestartsUnixMs = [Now - Minute] }));
        Assert.Equal(CoolerRestartBlock.None, Block(facts with { UptimeMs = 10 * Minute }));
        Assert.Equal(CoolerRestartBlock.None, Block(facts with { RestartsUnixMs = [] })); // nothing to wait for
    }

    /// <summary>A day's worth of times the clock contradicts: refused for a day of the PC being on, and it says what to do.</summary>
    [Fact]
    public void AnUnsureClock_SaysWhatToDo()
    {
        var started = Now - (60 * Minute);
        var decision = CoolerRestartRules.Decide(Fine with { UptimeMs = 60 * Minute, RestartsUnixMs = [.. Enumerable.Repeat(started, CoolerRestartRules.PerDay)] });
        Assert.Equal(new CoolerRestartDecision(CoolerRestartBlock.ClockUnsure, started + (24 * 60 * Minute)), decision);
        Assert.Equal("The PC's clock was changed, so SpaceDeck can't tell how often it restarted the cooler in the last 24 hours. Check the date and time in Windows and leave the PC on. Available again at 10:26 PM.",
            Text(new(Silent(CoolerRestartBlock.ClockUnsure) with { AvailableAtUnixMs = 2 })).Body);
        Assert.Equal("The PC has just started. SpaceDeck waits 10 minutes before another restart. Available again at 10:26 PM.",
            Text(new(Silent(CoolerRestartBlock.PcJustStarted) with { AvailableAtUnixMs = 2 })).Body);
        Assert.Contains(@"Free some disk space and wait a minute. If that doesn't help, delete C:\ProgramData\SpaceDeck\cooler-usb-restarts.txt, then restart the PC.",
            Text(new(Silent(CoolerRestartBlock.CannotRecord))).Body, StringComparison.Ordinal);
    }

    // ---- Pump --------------------------------------------------------------------------------------------------------

    private static TimeSpan S(double seconds) => TimeSpan.FromSeconds(seconds);

    private static PumpHistory Pump(int fromSecond, int toSecond, Func<int, float?> rpm)
    {
        var history = new PumpHistory();
        for (var s = fromSecond; s <= toSecond; s++)
        {
            history.Add(S(s), rpm(s));
        }

        return history;
    }

    [Fact]
    public void PumpHistory_NeedsTenSecondsOfReadings()
    {
        Assert.Equal(new PumpCheck(2900, 2900, false), Pump(0, 9, _ => 2900).Check(S(9.5), S(3)));
        Assert.Equal(new PumpCheck(2900, 2900, true), Pump(0, 10, _ => 2900).Check(S(10), S(3)));
        Assert.Equal(default, new PumpHistory().Check(S(10), S(3)));
    }

    [Fact]
    public void PumpHistory_ALowReadingCounts_UntilTenSecondsLater()
    {
        Assert.Equal(1200, Pump(0, 30, s => s == 25 ? 1200 : 2900).Check(S(30), S(3)).LowestRpm);
        Assert.Equal(2900, Pump(0, 37, s => s == 25 ? 1200 : 2900).Check(S(37), S(3)).LowestRpm);
    }

    [Fact]
    public void PumpHistory_AMissingReadingOrAGap_StartsOver()
    {
        Assert.False(Pump(0, 30, s => s == 25 ? null : 2900).Check(S(30), S(3)).IsCovered);
        Assert.Null(Pump(0, 30, s => s == 30 ? null : 2900).Check(S(30), S(3)).NowRpm);
        Assert.Null(Pump(0, 30, _ => 2900).Check(S(34), S(3)).NowRpm); // the polls stopped: that isn't "now"

        var gap = Pump(0, 5, _ => 2900);
        gap.Add(S(12), 2900);
        Assert.Equal(new PumpCheck(2900, 2900, false), gap.Check(S(12), S(3)));
    }

    [Fact]
    public void PumpHistory_FollowsTheSlowestPollInterval()
    {
        var gap = PumpHistory.MaxGap(5000);
        var history = new PumpHistory();
        foreach (var at in new[] { 0.0, 5.2, 10.4 })
        {
            history.Add(S(at), 2900);
        }

        Assert.True(history.Check(S(11), gap).IsCovered);
        Assert.Equal(S(3), PumpHistory.MaxGap(250));
    }

    [Fact]
    public void PumpWatch_AlarmsAtTheSecondLowReading_AndStays()
    {
        var watch = new PumpWatch(S(0));
        watch.Add(S(1), 2900);
        watch.Add(S(2), 940);
        Assert.Equal(CoolerPumpAlarm.None, watch.Alarm);
        watch.Add(S(3), 1200);
        watch.Add(S(4), 990);
        Assert.Equal(CoolerPumpAlarm.Slow, watch.Alarm);
        watch.Add(S(5), 2900);
        Assert.Equal((CoolerPumpAlarm.Slow, 940f), (watch.Alarm, watch.LowestRpm));

        watch = new PumpWatch(S(0)); // and two in a row, without a recovery between them
        watch.Add(S(1), 940);
        Assert.Equal(CoolerPumpAlarm.None, watch.Alarm);
        watch.Add(S(2), 940);
        Assert.Equal(CoolerPumpAlarm.Slow, watch.Alarm);
    }

    [Fact]
    public void PumpWatch_AlarmsWhenThePumpCantBeRead()
    {
        var watch = new PumpWatch(S(0));
        watch.Add(S(9), null);
        Assert.Equal(CoolerPumpAlarm.None, watch.Alarm);
        watch.Check(S(10));
        Assert.Equal(CoolerPumpAlarm.NoReading, watch.Alarm);
    }

    [Fact]
    public void PumpWatch_AfterAServiceStart_WaitsUntilTheHardwareIsOpen()
    {
        var watch = new PumpWatch(S(30), opensBy: S(120));
        watch.Check(S(129));
        Assert.Equal(CoolerPumpAlarm.None, watch.Alarm);
        watch.Check(S(130));
        Assert.Equal(CoolerPumpAlarm.NoReading, watch.Alarm);

        watch = new PumpWatch(S(30), opensBy: S(120));
        watch.Opened(S(5)); // other readings come: the pump's should too
        watch.Check(S(39));
        Assert.Equal(CoolerPumpAlarm.None, watch.Alarm);
        watch.Check(S(40));
        Assert.Equal(CoolerPumpAlarm.NoReading, watch.Alarm);
        watch.Add(S(41), 2900);
        watch.Add(S(42), null);
        watch.Add(S(43), 2900);
        Assert.Equal(CoolerPumpAlarm.NoReading, watch.Alarm);
        watch.Add(S(44), 2900);
        Assert.Equal((CoolerPumpAlarm.None, S(41)), (watch.Alarm, watch.FirstReadingAt!.Value));
    }

    /// <summary>Somebody restarts the sensors again and again: a pump that is gone is still told.</summary>
    [Fact]
    public void PumpWatch_InterruptedAgainAndAgain_StillAlarms()
    {
        var watch = new PumpWatch(S(0));
        watch.Add(S(5), 2900);
        for (var s = 10; s < 135; s += 5)
        {
            watch.Interrupted(S(s), S(120));
            watch.Check(S(s + 4.9));
            Assert.Equal(CoolerPumpAlarm.None, watch.Alarm);
        }

        watch.Check(S(135));
        Assert.Equal((CoolerPumpAlarm.NoReading, true), (watch.Alarm, watch.MayEnd));

        // Read normally again, then lost without an interruption: that alarm stays.
        watch.Add(S(136), 2900);
        watch.Add(S(137), 2900);
        Assert.Equal(CoolerPumpAlarm.None, watch.Alarm);
        watch.Check(S(147));
        watch.Add(S(148), 2900);
        watch.Add(S(149), 2900);
        Assert.Equal((CoolerPumpAlarm.NoReading, false), (watch.Alarm, watch.MayEnd));
    }

    // ---- Sensors and device --------------------------------------------------------------------------------------------

    [Fact]
    public void Sensors_ThePumpComesFromTheMotherboard_NeverFromTheCooler()
    {
        var catalog = new SensorCatalog(1,
        [
            new HardwareInfo("cooler", "Lian Li GA II LCD", HardwareKind.Cooler, null, "lianli"),
            new HardwareInfo("chip", "Nuvoton NCT6687D", HardwareKind.SuperIo, null, "lhm"),
            new HardwareInfo("cpu", "Intel Core i9", HardwareKind.Cpu, null, "lhm"),
        ],
        [
            Sensor("cooler", "Pump", SensorKind.Fan),
            Sensor("chip", "Pump Fan", SensorKind.Fan),
            Sensor("chip", "Pump Fan", SensorKind.Control),
            Sensor("chip", "CPU Fan", SensorKind.Fan),
            Sensor("cpu", "CPU Package", SensorKind.Temperature),
            Sensor("cpu", "Core #1 Distance to TjMax", SensorKind.Temperature),
            Sensor("chip", "CPU", SensorKind.Temperature),
        ]);

        Assert.Equal([1], CoolerRestartSensors.PumpHeaders(catalog));
        Assert.Equal([4], CoolerRestartSensors.CpuTemperatures(catalog));

        static SensorInfo Sensor(string hardware, string name, SensorKind kind) => new($"{hardware}/{name}/{kind}", hardware, name, kind, "", "lhm", null);
    }

    [Fact]
    public void Sensors_SeveralPumpHeaders_TheLowestCounts_AndNoneMayBeMissing()
    {
        Assert.Equal(900, CoolerRestartSensors.Lowest([2900, 900, 5], [0, 1]));
        Assert.Null(CoolerRestartSensors.Lowest([2900, null], [0, 1]));
        Assert.Null(CoolerRestartSensors.Lowest([2900], []));
        Assert.Equal(60, CoolerRestartSensors.Highest([41, null, 60], [0, 1, 2]));
        Assert.Null(CoolerRestartSensors.Highest([null], [0]));
    }

    [Theory]
    [InlineData(@"USB\VID_0416&PID_7395\6&1a2b3c4d&0&3", true)]
    [InlineData(@"USB\VID_0416&PID_7391\CA_II-Vision(1)", true)]
    [InlineData(@"usb\vid_0416&pid_7395\123", true)]
    [InlineData(@"USB\VID_0416&PID_7395&MI_00\7&1e605747&1&0000", false)] // one interface, not the device
    [InlineData(@"USB\VID_0416&PID_8041\7&8b2153a&0&2", false)] // the wireless fans' dongle
    [InlineData(@"HID\VID_0416&PID_7395\7&1", false)]
    [InlineData(@"USB\VID_0416&PID_7395\", false)]
    [InlineData(@"USB\VID_0416&PID_7395\*", false)]
    [InlineData(@"USB\VID_0416&PID_7395\1"" /remove-device ""x", false)]
    [InlineData(@"USB\VID_0416&PID_7395\1\2", false)]
    [InlineData(null, false)]
    public void Device_IsExactlyTheCooler(string? id, bool expected) => Assert.Equal(expected, CoolerUsbDevice.IsCooler(id));

    [Fact]
    public void Device_ProductHasNoSerialNumber() => Assert.Equal(@"USB\VID_0416&PID_7395", CoolerUsbDevice.Product(@"USB\VID_0416&PID_7395\serial"));

    // ---- Words (Controls board, 0.3.0) -----------------------------------------------------------------------------------

    private static CoolerRestartContent Text(CoolerRestartInput input, TemperatureUnit unit = TemperatureUnit.Celsius) =>
        CoolerRestartText.Describe(input, t => t.ToUnixTimeMilliseconds() == 1 ? "10:16 PM" : "10:26 PM", unit, CultureInfo.InvariantCulture);

    private static CoolerRestartMessage Silent(CoolerRestartBlock block = CoolerRestartBlock.None, CoolerRestartStage stage = CoolerRestartStage.None) =>
        new(block, stage, SilentSinceUnixMs: 1, PumpRpm: 2910, CpuCelsius: 41, PumpHeader: "Pump Fan");

    [Fact]
    public void Text_NothingWhileTheCoolerAnswers()
    {
        Assert.Equal(CoolerRestartView.Hidden, Text(new(new(CoolerRestartBlock.NoCooler))).View);
        Assert.Equal(CoolerRestartView.Hidden, Text(new(new(CoolerRestartBlock.Answering))).View);
        Assert.Equal(CoolerRestartView.Hidden, Text(new(null)).View);
    }

    [Fact]
    public void Text_Offered_ThenAsked() // the board's words
    {
        Assert.Equal(new CoolerRestartContent(CoolerRestartView.Offered, "No coolant reading since 10:16 PM.",
            "The motherboard's Pump Fan header reads 2,910 RPM.", "Restart cooler USB…", true), Text(new(Silent())));
        Assert.Equal(new CoolerRestartContent(CoolerRestartView.Asking, "Restart the cooler's USB connection?",
            "Coolant and the cooler screen stop for a few seconds. The motherboard's Pump Fan header reads 2,910 RPM. Go on only if the cooler's pump is connected to that header.",
            "Restart cooler USB", true, "Cancel"), Text(new(Silent(), IsAsking: true)));
    }

    [Fact]
    public void Text_Blocked_SaysWhy_AlsoWhileAsking()
    {
        var slow = Silent(CoolerRestartBlock.PumpSlow) with { PumpRpm = 900 };
        var expected = new CoolerRestartContent(CoolerRestartView.Blocked, "No coolant reading since 10:16 PM.",
            "Restarting needs the motherboard's Pump Fan header at 1,500 RPM or more. It reads 900.", "Restart cooler USB…");
        Assert.Equal(expected, Text(new(slow)));
        Assert.Equal(expected, Text(new(slow, IsAsking: true)));

        Assert.Equal("Just restarted. Available again at 10:26 PM.", Text(new(Silent(CoolerRestartBlock.TooSoon) with { AvailableAtUnixMs = 2 })).Body);
        Assert.Equal("Restarting needs the CPU below 70 °C. It is at 82 °C. Close programs that keep it busy and wait a moment.", Text(new(Silent(CoolerRestartBlock.CpuHot) with { CpuCelsius = 82 })).Body);
        Assert.Equal("Restarting needs the CPU below 158 °F. It is at 180 °F. Close programs that keep it busy and wait a moment.",
            Text(new(Silent(CoolerRestartBlock.CpuHot) with { CpuCelsius = 82 }), TemperatureUnit.Fahrenheit).Body);
        Assert.Equal("not you", Text(new(Silent(), ChangesRefused: "not you")).Body);
        Assert.False(Text(new(Silent(), ChangesRefused: "not you")).CanPressPrimary);
    }

    [Fact]
    public void Text_EveryBlock_HasWordsAndNoButton()
    {
        foreach (var block in Enum.GetValues<CoolerRestartBlock>().Append((CoolerRestartBlock)99)
            .Except([CoolerRestartBlock.None, CoolerRestartBlock.NoCooler, CoolerRestartBlock.Answering]))
        {
            var content = Text(new(Silent(block)));
            Assert.Equal(CoolerRestartView.Blocked, content.View);
            Assert.EndsWith(".", content.Body, StringComparison.Ordinal);
            Assert.False(content.CanPressPrimary);
        }
    }

    /// <summary>The new look writes "cooler’s" everywhere, also in the status line's half of the same sentence.</summary>
    [Fact]
    public void Text_InTheNewLook_HasOneKindOfApostrophe()
    {
        foreach (var block in Enum.GetValues<CoolerRestartBlock>())
        {
            foreach (var stage in Enum.GetValues<CoolerRestartStage>())
            {
                foreach (var alarm in Enum.GetValues<CoolerPumpAlarm>())
                {
                    foreach (var isAsking in new[] { false, true })
                    {
                        var content = Text(new(Silent(block, stage) with { PumpAlarm = alarm }, IsAsking: isAsking));
                        Assert.DoesNotContain('\'', PlainWords.Of(content.Title)! + PlainWords.Of(content.Body));
                    }
                }
            }
        }

        Assert.Equal("The motherboard’s Pump Fan header reads 2,910 RPM.", PlainWords.Of(Text(new(Silent())).Body));
    }

    [Fact]
    public void Text_AnOlderCollector()
    {
        var content = Text(new(null, IsSilentWithOlderCollector: true));
        Assert.Equal((CoolerRestartView.Blocked, "Update SpaceDeck's background service first.", false), (content.View, content.Body, content.CanPressPrimary));
    }

    [Fact]
    public void Text_Working_Answering_NoAnswer() // the board's words
    {
        var working = new CoolerRestartContent(CoolerRestartView.Working, "Restarting the cooler's USB connection…",
            "Watching the pump header while it restarts.", "Restarting…");
        Assert.Equal(working, Text(new(Silent(CoolerRestartBlock.Running, CoolerRestartStage.Working))));
        Assert.Equal(working, Text(new(Silent(), IsSending: true)));

        Assert.Equal(new CoolerRestartContent(CoolerRestartView.AnsweringAgain, "The cooler is answering again.", "Coolant is 28 °C."),
            Text(new(new(CoolerRestartBlock.Answering, CoolerRestartStage.AnsweringAgain, CoolantCelsius: 28.2f))));

        var noAnswer = Silent(CoolerRestartBlock.TooSoon, CoolerRestartStage.StillNoAnswer);
        Assert.Equal(new CoolerRestartContent(CoolerRestartView.NoAnswer, "Still no answer from the cooler.",
            "Shut the PC down fully, then start it again.", SecondaryText: "Copy details"), Text(new(noAnswer)));

        // Windows refused, and a check failed before the next try: which one, without a number that has changed since.
        var stopped = noAnswer with { Stage = CoolerRestartStage.WindowsRefused, CpuCelsius = 41, LastRun = new CoolerRestartRun(1, 1, 3010, 2910, 2900, CoolerRestartBlock.CpuHot) };
        Assert.Equal("Windows refused, and SpaceDeck didn't try again. Restarting needs the CPU below 70 °C. Shut the PC down fully, then start it again.",
            Text(new(stopped)).Body);
        Assert.StartsWith("Windows couldn't restart its USB connection.", Text(new(stopped with { LastRun = null })).Body, StringComparison.Ordinal);

        // Ten minutes later it may be tried again, after the same question.
        var again = noAnswer with { Block = CoolerRestartBlock.None };
        Assert.Equal(("Restart cooler USB…", true, "Copy details"), (Text(new(again)).PrimaryText, Text(new(again)).CanPressPrimary, Text(new(again)).SecondaryText));
        Assert.Equal(CoolerRestartView.Asking, Text(new(again, IsAsking: true)).View);
    }

    [Fact]
    public void Text_APumpAlarm_ComesFirst()
    {
        var message = Silent(CoolerRestartBlock.Running, CoolerRestartStage.Working) with
        {
            PumpAlarm = CoolerPumpAlarm.Slow,
            LastRun = new CoolerRestartRun(1, 1, 0, 2910, 900),
        };
        var content = Text(new(message));
        Assert.True(content.IsPumpAlarm);
        Assert.Equal("The Pump Fan header dropped to 900 RPM.", content.Title);
        Assert.True(Text(new(message with { Stage = CoolerRestartStage.AnsweringAgain, PumpAlarm = CoolerPumpAlarm.NoReading })).IsPumpAlarm);
    }

    /// <summary>Ten minutes later the restart is offered again: the question mustn't hide what the pump did.</summary>
    [Fact]
    public void Text_TheQuestion_StillTellsOfThePumpAlarm()
    {
        var message = Silent(stage: CoolerRestartStage.StillNoAnswer) with { PumpAlarm = CoolerPumpAlarm.Slow, LastRun = new CoolerRestartRun(1, 1, 0, 2910, 900) };
        var question = Text(new(message, IsAsking: true));
        Assert.Equal((CoolerRestartView.Asking, true), (question.View, question.IsPumpAlarm));
        Assert.Contains("It dropped to 900 RPM during the last restart.", question.Body, StringComparison.Ordinal);
        Assert.Contains("couldn't be read", Text(new(message with { PumpAlarm = CoolerPumpAlarm.NoReading }, IsAsking: true)).Body, StringComparison.Ordinal);
        Assert.False(Text(new(message with { PumpAlarm = CoolerPumpAlarm.None }, IsAsking: true)).IsPumpAlarm);
    }

    /// <summary>With two pump headers the alarm belongs to the one that dropped, not to the slowest one now.</summary>
    [Fact]
    public void ThePumpAlarm_NamesItsOwnHeader()
    {
        var watch = new PumpWatch(S(0));
        watch.Add(S(1), 900, "Water Pump");
        watch.Add(S(2), 900, "Water Pump");
        watch.Add(S(3), 2000, "AIO Pump");
        Assert.Equal((CoolerPumpAlarm.Slow, "Water Pump"), (watch.Alarm, watch.Header));

        var message = Silent(stage: CoolerRestartStage.StillNoAnswer) with
        {
            PumpHeader = "AIO Pump", PumpAlarm = watch.Alarm, LastRun = new CoolerRestartRun(1, 1, 0, 2000, 900, PumpHeader: watch.Header),
        };
        Assert.Equal("The Water Pump header dropped to 900 RPM.", Text(new(message)).Title);
        Assert.Contains("AIO Pump header reads 2,910 RPM. The Water Pump header dropped to 900 RPM", Text(new(message, IsAsking: true)).Body, StringComparison.Ordinal);

        watch = new PumpWatch(S(0));
        watch.Add(S(1), 2000, "AIO Pump");
        watch.Add(S(11), null, "Water Pump");
        watch.Add(S(12), 2000, "AIO Pump");
        Assert.Equal((CoolerPumpAlarm.NoReading, "Water Pump"), (watch.Alarm, watch.Header));
    }

    /// <summary>The pump may be on the CPU fan header (as some manuals say): then "it is at 0" would help nobody.</summary>
    [Fact]
    public void Text_AnUnusedPumpHeader_SaysWhatToDo()
    {
        Assert.Equal("The motherboard's Pump Fan header reads 0 RPM, so SpaceDeck can't tell whether the pump runs. If the pump is connected to another header, such as CPU Fan, "
                + "SpaceDeck can't restart the cooler: shut the PC down fully, then start it again.",
            Text(new(Silent(CoolerRestartBlock.PumpSlow) with { PumpRpm = 0, PumpElsewhere = "CPU Fan" })).Body);
        Assert.StartsWith("This motherboard has no header named for a pump",
            Text(new(Silent(CoolerRestartBlock.PumpNoReading) with { PumpRpm = null, PumpHeader = null, PumpElsewhere = "Fan #1" })).Body, StringComparison.Ordinal);
        Assert.Equal("Restarting needs the pump speed from the motherboard, and there is no reading.",
            Text(new(Silent(CoolerRestartBlock.PumpNoReading) with { PumpRpm = null })).Body);
    }

    [Fact]
    public void Details_AreFacts()
    {
        var text = CoolerRestartText.Details(Silent(stage: CoolerRestartStage.WindowsRefused) with { LastRun = new CoolerRestartRun(Now, 3, 3010, 2910, null) },
            "0.3.0", null);
        Assert.Contains("WindowsRefused", text, StringComparison.Ordinal);
        Assert.Contains("Tries: 3, Windows' answer: 3010", text, StringComparison.Ordinal);
        Assert.Contains("2910 RPM before, lowest no reading", text, StringComparison.Ordinal);
    }

    /// <summary>The values: Tctl/Tdie, Package, CCD1 of one processor.</summary>
    [Theory]
    [InlineData(55f, 111f, 54f, 55f)] // a wrong value of the power controller
    [InlineData(75f, 60f, 74f, 75f)] // hot is hot
    [InlineData(50f, 60f, 72f, 72f)] // the other real ones count
    [InlineData(null, 90f, 54f, 90f)] // the real one is missing right now: everything counts, as before
    [InlineData(0f, 90f, null, 90f)] // 0 °C is no reading
    [InlineData(float.NaN, 90f, null, 90f)]
    [InlineData(null, null, null, null)]
    public void Sensors_AWrongCpuTemperature_StopsNothing_ButOnlyBesideTheRealOne(float? real, float? package, float? ccd, float? expected) =>
        Assert.Equal(expected, Hottest([real, package, ccd], "Core (Tctl/Tdie)", "Package", "CCD1 (Tdie)"));

    [Fact]
    public void Sensors_TheOnlyCpuTemperature_AlwaysCounts()
    {
        Assert.Equal(77, Hottest([77], "Core (Tctl)"));
        Assert.Equal(90, Hottest([90], "Package"));
        Assert.Equal(50, Hottest([77, 50], "Core (Tctl)", "Core (Tdie)")); // Threadripper 1950X
        Assert.Equal(90, Hottest([90, 60], "CPU Package", "Core Max")); // Intel
    }

    private static float? Hottest(float?[] values, params string[] names)
    {
        var catalog = new SensorCatalog(1, [new HardwareInfo("cpu", "CPU", HardwareKind.Cpu, null, "lhm")],
            [.. names.Select(n => new SensorInfo("cpu/" + n, "cpu", n, SensorKind.Temperature, "", "lhm", null))]);
        return CoolerRestartSensors.HottestCpu(values, CoolerRestartSensors.CpuTemperatures(catalog), CoolerRestartSensors.MisleadingCpuTemperatures(catalog));
    }
}
