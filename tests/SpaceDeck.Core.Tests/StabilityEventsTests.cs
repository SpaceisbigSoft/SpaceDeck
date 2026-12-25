using SpaceDeck.Core.Stability;

namespace SpaceDeck.Core.Tests;

/// <summary>Decoding System log events (sample XML as <c>EventRecord.ToXml()</c> gives it).</summary>
public class StabilityEventsTests
{
    internal const string KernelPower41Bsod = """
        <Event xmlns="http://schemas.microsoft.com/win/2004/08/events/event">
          <System>
            <Provider Name="Microsoft-Windows-Kernel-Power" Guid="{331c3b3a-2005-44c2-ac5e-77220c37d6b4}" />
            <EventID>41</EventID>
            <Version>9</Version>
            <Level>1</Level>
            <Task>63</Task>
            <Opcode>0</Opcode>
            <Keywords>0x8000400000000002</Keywords>
            <TimeCreated SystemTime="2026-12-04T21:16:02.4960817Z" />
            <EventRecordID>12345</EventRecordID>
            <Correlation />
            <Execution ProcessID="4" ThreadID="8" />
            <Channel>System</Channel>
            <Computer>DESKTOP</Computer>
            <Security UserID="S-1-5-18" />
          </System>
          <EventData>
            <Data Name="BugcheckCode">159</Data>
            <Data Name="BugcheckParameter1">0x3</Data>
            <Data Name="BugcheckParameter2">0xffffc00b1e2f4060</Data>
            <Data Name="BugcheckParameter3">0xfffff8034a2a7750</Data>
            <Data Name="BugcheckParameter4">0xffffc00b2cfa8010</Data>
            <Data Name="SleepInProgress">0</Data>
            <Data Name="PowerButtonTimestamp">0</Data>
            <Data Name="BootAppStatus">0</Data>
            <Data Name="Checkpoint">0</Data>
            <Data Name="ConnectedStandbyInProgress">false</Data>
            <Data Name="SystemSleepTransitionsToOn">0</Data>
            <Data Name="CsEntryScenarioInstanceId">0</Data>
            <Data Name="BugcheckInfoFromEFI">false</Data>
            <Data Name="CheckpointStatus">0</Data>
            <Data Name="CsEntryScenarioInstanceIdV2">0</Data>
            <Data Name="LongPowerButtonPressDetected">false</Data>
          </EventData>
        </Event>
        """;

    internal const string KernelPower41PowerButton = """
        <Event xmlns="http://schemas.microsoft.com/win/2004/08/events/event">
          <System>
            <Provider Name="Microsoft-Windows-Kernel-Power" />
            <EventID>41</EventID>
            <Level>1</Level>
            <TimeCreated SystemTime="2026-12-01T08:00:10.0000000Z" />
            <EventRecordID>9000</EventRecordID>
          </System>
          <EventData>
            <Data Name="BugcheckCode">0</Data>
            <Data Name="BugcheckParameter1">0x0</Data>
            <Data Name="BugcheckParameter2">0x0</Data>
            <Data Name="BugcheckParameter3">0x0</Data>
            <Data Name="BugcheckParameter4">0x0</Data>
            <Data Name="SleepInProgress">0</Data>
            <Data Name="PowerButtonTimestamp">134096831880000000</Data>
          </EventData>
        </Event>
        """;

    internal const string BugCheck1001 = """
        <Event xmlns="http://schemas.microsoft.com/win/2004/08/events/event">
          <System>
            <Provider Name="Microsoft-Windows-WER-SystemErrorReporting" Guid="{ABCE23E7-DE45-4366-8631-84FA6C525952}" EventSourceName="BugCheck" />
            <EventID Qualifiers="16384">1001</EventID>
            <Level>2</Level>
            <TimeCreated SystemTime="2026-12-04T21:17:40.1000000Z" />
            <EventRecordID>12380</EventRecordID>
          </System>
          <EventData>
            <Data Name="param1">0x0000009f (0x0000000000000003, 0xffffc00b1e2f4060, 0xfffff8034a2a7750, 0xffffc00b2cfa8010)</Data>
            <Data Name="param2">C:\WINDOWS\Minidump\120426-10000-01.dmp</Data>
            <Data Name="param3">5c1f8a3e-0000-0000-0000-000000000000</Data>
          </EventData>
        </Event>
        """;

    internal const string Dirty6008 = """
        <Event xmlns="http://schemas.microsoft.com/win/2004/08/events/event">
          <System>
            <Provider Name="EventLog" />
            <EventID Qualifiers="32768">6008</EventID>
            <Level>2</Level>
            <TimeCreated SystemTime="2026-12-04T21:16:20.0000000Z" />
            <EventRecordID>12350</EventRecordID>
          </System>
          <EventData>
            <Data>22:14:02</Data>
            <Data>&#8206;04/&#8206;12/&#8206;2026</Data>
            <Data></Data>
            <Data></Data>
            <Data>2602</Data>
            <Data></Data>
            <Data></Data>
            <Binary>EA070C00050004001600</Binary>
          </EventData>
        </Event>
        """;

    internal const string Whea19 = """
        <Event xmlns="http://schemas.microsoft.com/win/2004/08/events/event">
          <System>
            <Provider Name="Microsoft-Windows-WHEA-Logger" Guid="{c26c4f3c-3f66-4e99-8f8a-39405cfed220}" />
            <EventID>19</EventID>
            <Level>3</Level>
            <TimeCreated SystemTime="2026-12-03T18:22:10.0000000Z" />
            <EventRecordID>11000</EventRecordID>
          </System>
          <EventData>
            <Data Name="ErrorSource">1</Data>
            <Data Name="ApicId">4</Data>
            <Data Name="MCABank">5</Data>
            <Data Name="MciStat">0x9c00000000010151</Data>
            <Data Name="MciAddr">0x0</Data>
            <Data Name="MciMisc">0x0</Data>
            <Data Name="ErrorType">9</Data>
            <Data Name="Length">936</Data>
          </EventData>
        </Event>
        """;

    internal const string Whea19Description = "A corrected hardware error has occurred.\r\n\r\nReported by component: Processor Core\r\nError Source: Corrected Machine Check\r\nError Type: Cache Hierarchy Error\r\nProcessor APIC ID: 4\r\n\r\nThe details view of this entry contains further information.";

    internal const string Whea18Fatal = """
        <Event xmlns="http://schemas.microsoft.com/win/2004/08/events/event">
          <System>
            <Provider Name="Microsoft-Windows-WHEA-Logger" />
            <EventID>18</EventID>
            <Level>2</Level>
            <TimeCreated SystemTime="2026-12-04T21:16:30.0000000Z" />
            <EventRecordID>12360</EventRecordID>
          </System>
          <EventData>
            <Data Name="ErrorSource">0</Data>
            <Data Name="ApicId">2</Data>
            <Data Name="MCABank">0</Data>
          </EventData>
        </Event>
        """;

    internal const string Whea17Pcie = """
        <Event xmlns="http://schemas.microsoft.com/win/2004/08/events/event">
          <System>
            <Provider Name="Microsoft-Windows-WHEA-Logger" />
            <EventID>17</EventID>
            <Level>3</Level>
            <TimeCreated SystemTime="2026-12-02T10:00:00.0000000Z" />
            <EventRecordID>10500</EventRecordID>
          </System>
          <EventData>
            <Data Name="ErrorSource">4</Data>
          </EventData>
        </Event>
        """;

    internal const string Whea17Description = "A corrected hardware error has occurred.\r\n\r\nComponent: PCI Express Root Port\r\nError Source: Advanced Error Reporting (PCI Express)\r\n\r\nPrimary Bus:Device:Function: 0x0:0x1:0x1\r\nSecondary Bus:Device:Function: 0x0:0x0:0x0\r\nPrimary Device Name:PCI\\VEN_1022&DEV_1483&SUBSYS_88081043&REV_00\r\nSecondary Device Name:";

    [Fact]
    public void SystemEvent_ReadsTheSystemPartAndNamedData()
    {
        var e = SystemEvent.Parse(KernelPower41Bsod);

        Assert.NotNull(e);
        Assert.Equal("Microsoft-Windows-Kernel-Power", e.Provider);
        Assert.Equal(41, e.EventId);
        Assert.Equal(12345, e.RecordId);
        Assert.Equal(1, e.Level);
        Assert.Equal(new DateTimeOffset(2026, 12, 4, 21, 16, 2, TimeSpan.Zero).AddTicks(4_960_817), e.TimeCreated);
        Assert.Equal("159", e.Named("bugcheckcode"));
        Assert.Equal("0x3", e.At(1));
        Assert.Null(e.Named("NoSuchField"));
    }

    [Theory]
    [InlineData("")]
    [InlineData("not xml")]
    [InlineData("<Event><System><EventID>41</EventID></System></Event>")]
    [InlineData("<!DOCTYPE x [<!ENTITY a \"b\">]><Event />")]
    public void SystemEvent_RejectsWhatIsntAnEvent(string xml)
    {
        Assert.Null(SystemEvent.Parse(xml));
    }

    [Fact]
    public void KernelPower41_WithABlueScreen_DecodesTheStopCodeAndParameters()
    {
        var kp = StabilityEvents.KernelPower(SystemEvent.Parse(KernelPower41Bsod));

        Assert.NotNull(kp);
        Assert.Equal(0x9Fu, kp.BugCheckCode);
        Assert.Equal(new ulong[] { 0x3, 0xffffc00b1e2f4060, 0xfffff8034a2a7750, 0xffffc00b2cfa8010 }, kp.Parameters);
        Assert.False(kp.PowerButtonHeld);
        Assert.Equal(12345, kp.RecordId);
    }

    [Fact]
    public void KernelPower41_WithAPowerButtonTimestamp_MeansTheButtonWasHeld()
    {
        var kp = StabilityEvents.KernelPower(SystemEvent.Parse(KernelPower41PowerButton));

        Assert.NotNull(kp);
        Assert.Equal(0u, kp.BugCheckCode);
        Assert.True(kp.PowerButtonHeld);
        Assert.Equal(134096831880000000ul, kp.PowerButtonTimestamp);
    }

    [Fact]
    public void KernelPower_IgnoresOtherEvents()
    {
        Assert.Null(StabilityEvents.KernelPower(SystemEvent.Parse(BugCheck1001)));
        Assert.Null(StabilityEvents.KernelPower(null));
    }

    [Fact]
    public void BugCheck1001_ReadsCodeParametersAndDump()
    {
        var bc = StabilityEvents.BugCheck(SystemEvent.Parse(BugCheck1001));

        Assert.NotNull(bc);
        Assert.Equal(0x9Fu, bc.Code);
        Assert.Equal(new ulong[] { 0x3, 0xffffc00b1e2f4060, 0xfffff8034a2a7750, 0xffffc00b2cfa8010 }, bc.Parameters);
        Assert.Equal(@"C:\WINDOWS\Minidump\120426-10000-01.dmp", bc.DumpPath);
    }

    [Fact]
    public void DirtyShutdown6008_QuotesWindowsTimeWithoutDirectionMarks()
    {
        var dirty = StabilityEvents.Dirty(SystemEvent.Parse(Dirty6008));

        Assert.NotNull(dirty);
        Assert.Equal("The previous system shutdown at 22:14:02 on 04/12/2026 was unexpected.", dirty.Text);
    }

    [Fact]
    public void Whea19_UsesTheMessageLines()
    {
        var whea = StabilityEvents.Whea(SystemEvent.Parse(Whea19), Whea19Description);

        Assert.NotNull(whea);
        Assert.False(whea.IsFatal);
        Assert.Equal(19, whea.EventId);
        Assert.Equal("Processor Core", whea.Component);
        Assert.Equal("Corrected Machine Check", whea.ErrorSource);
        Assert.Equal("Cache Hierarchy Error", whea.ErrorType);
        Assert.Equal("APIC ID 4 · MCA bank 5", whea.Details);
        Assert.Equal(11000, whea.RecordId);
    }

    [Fact]
    public void Whea_WithoutAMessage_FallsBackToTheIdAndNumericSource()
    {
        var corrected = StabilityEvents.Whea(SystemEvent.Parse(Whea19), null);
        var fatal = StabilityEvents.Whea(SystemEvent.Parse(Whea18Fatal), null);

        Assert.NotNull(corrected);
        Assert.Equal("Processor", corrected.Component);
        Assert.Equal("Corrected Machine Check", corrected.ErrorSource);
        Assert.Null(corrected.ErrorType);

        Assert.NotNull(fatal);
        Assert.True(fatal.IsFatal);
        Assert.Equal("Machine Check Exception", fatal.ErrorSource);
        Assert.Equal("APIC ID 2 · MCA bank 0", fatal.Details);
    }

    [Fact]
    public void Whea17_PciExpress_NamesTheDevice()
    {
        var whea = StabilityEvents.Whea(SystemEvent.Parse(Whea17Pcie), Whea17Description);

        Assert.NotNull(whea);
        Assert.Equal("PCI Express Root Port", whea.Component);
        Assert.Equal("Advanced Error Reporting (PCI Express)", whea.ErrorSource);
        Assert.Equal(@"PCI\VEN_1022&DEV_1483&SUBSYS_88081043&REV_00", whea.Details);
        Assert.Equal("PCI Express (AER)", StabilityEvents.Whea(SystemEvent.Parse(Whea17Pcie), null)?.ErrorSource);
    }

    /// <summary>A real one (learn.microsoft.com/answers/questions/4069720): a boot record some PCs log at every start.</summary>
    internal const string Whea3Note = """
        <Event xmlns="http://schemas.microsoft.com/win/2004/08/events/event">
          <System>
            <Provider Name="Microsoft-Windows-WHEA-Logger" Guid="{c26c4f3c-3f66-4e99-8f8a-39405cfed220}" />
            <EventID>3</EventID>
            <Version>0</Version>
            <Level>4</Level>
            <Task>0</Task>
            <Opcode>0</Opcode>
            <Keywords>0x8000000000000002</Keywords>
            <TimeCreated SystemTime="2023-12-09T11:59:54.7439081Z" />
            <EventRecordID>5215</EventRecordID>
            <Channel>System</Channel>
          </System>
          <EventData>
            <Data Name="Length">254</Data>
            <Data Name="RawData">435045520101FFFFFFFF01000300000001000000FE000000</Data>
          </EventData>
        </Event>
        """;

    [Fact]
    public void Whea3_AnInformationNote_IsNoHardwareError()
    {
        var note = SystemEvent.Parse(Whea3Note);

        Assert.True(StabilityEvents.IsWheaNote(note));
        Assert.Null(StabilityEvents.Whea(note, "A hardware event has occurred."));
        Assert.False(StabilityEvents.IsWheaNote(SystemEvent.Parse(Whea19)));
        Assert.False(StabilityEvents.IsWheaNote(SystemEvent.Parse(KernelPower41Bsod)));
    }

    [Theory]
    [InlineData(1, 0, true)] // no level
    [InlineData(5, 4, true)]
    [InlineData(1, 2, false)]
    [InlineData(5, 3, false)] // an unknown id with a warning still counts
    [InlineData(17, 4, false)] // these ids report an error whatever the level
    [InlineData(19, 0, false)]
    [InlineData(47, 4, false)]
    public void WheaNotes_GoByLevel_ExceptForTheKnownErrorIds(int id, int level, bool note)
    {
        var e = SystemEvent.Parse(Whea3Note)! with { EventId = id, Level = level };

        Assert.Equal(note, StabilityEvents.IsWheaNote(e));
        Assert.Equal(note, StabilityEvents.Whea(e, null) is null);
    }

    [Theory]
    [InlineData(18, 0, true)]
    [InlineData(46, 4, true)]
    [InlineData(18, 3, false)]
    [InlineData(19, 4, false)]
    [InlineData(19, 2, true)]
    public void Whea_WithoutAnErrorLevel_IsFatalByItsId(int id, int level, bool fatal)
    {
        var e = SystemEvent.Parse(Whea3Note)! with { EventId = id, Level = level };

        Assert.Equal(fatal, StabilityEvents.Whea(e, null)?.IsFatal);
    }

    [Theory]
    [InlineData("159", 159ul)]
    [InlineData("0x9F", 0x9Ful)]
    [InlineData(" 0x0000000000000003 ", 3ul)]
    [InlineData("0xffffc00b1e2f4060", 0xffffc00b1e2f4060ul)]
    public void ParseNumber_TakesDecimalAndHex(string text, ulong expected)
    {
        Assert.Equal(expected, StabilityEvents.ParseNumber(text));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("-1")]
    [InlineData("0xZZ")]
    public void ParseNumber_RejectsTheRest(string? text)
    {
        Assert.Null(StabilityEvents.ParseNumber(text));
    }

    [Fact]
    public void Queries_FilterByProviderIdAndAge()
    {
        Assert.Equal(
            "*[System[Provider[@Name='Microsoft-Windows-Kernel-Power'] and EventID=41 and TimeCreated[timediff(@SystemTime) <= 2592000000]]]",
            StabilityEvents.Query(StabilityEvents.KernelPowerProvider, 41, 30));
        Assert.Equal(
            "*[System[Provider[@Name='Microsoft-Windows-WHEA-Logger'] and TimeCreated[timediff(@SystemTime) <= 86400000]]]",
            StabilityEvents.Query(StabilityEvents.WheaProvider, null, 1));
        Assert.Equal("*[System[Provider[@Name='Microsoft-Windows-WHEA-Logger']]]", StabilityEvents.LiveQuery(StabilityEvents.WheaProvider));
    }

    [Theory]
    [InlineData(0x124u, "WHEA_UNCORRECTABLE_ERROR")]
    [InlineData(0x9Fu, "DRIVER_POWER_STATE_FAILURE")]
    [InlineData(0x133u, "DPC_WATCHDOG_VIOLATION")]
    [InlineData(0x1Au, "MEMORY_MANAGEMENT")]
    [InlineData(0x3Bu, "SYSTEM_SERVICE_EXCEPTION")]
    [InlineData(0xD1u, "DRIVER_IRQL_NOT_LESS_OR_EQUAL")]
    [InlineData(0xEFu, "CRITICAL_PROCESS_DIED")]
    [InlineData(0x101u, "CLOCK_WATCHDOG_TIMEOUT")]
    [InlineData(0xB8u, "ATTEMPTED_SWITCH_FROM_DPC")]
    [InlineData(0x1000007Eu, "SYSTEM_THREAD_EXCEPTION_NOT_HANDLED_M")]
    public void BugChecks_NameTheCommonCodes(uint code, string name)
    {
        Assert.Equal(name, BugChecks.Name(code));
        Assert.False(string.IsNullOrWhiteSpace(BugChecks.Meaning(code)));
        Assert.Equal($"0x{code:X8} {name}", BugChecks.Title(code));
    }

    [Fact]
    public void BugChecks_UnknownCode_IsJustTheCode()
    {
        Assert.Null(BugChecks.Name(0x12345));
        Assert.Null(BugChecks.Name(0x1E0));
        Assert.Null(BugChecks.Meaning(0x12345));
        Assert.Equal("0x00012345", BugChecks.Title(0x12345));
        Assert.Equal(new[] { "", "", "", "" }, BugChecks.ParameterNotes(0x12345, [1, 2, 3, 4]));
    }

    [Fact]
    public void BugChecks_AHardwareErrorMayBeAFaultyPart() =>
        Assert.Contains("may be faulty", BugChecks.Meaning(0x124), StringComparison.Ordinal);

    [Fact]
    public void BugChecks_DecodeParameters()
    {
        var whea = BugChecks.ParameterNotes(0x124, [0, 0xffff, 0xbe000000, 0x800400]);
        Assert.Equal("Error source: Machine Check Exception", whea[0]);
        Assert.Equal("MCi_STATUS, high 32 bits", whea[2]);

        var power = BugChecks.ParameterNotes(0x9F, [0x3, 1, 2, 3]);
        Assert.StartsWith("A device held a power request too long", power[0], StringComparison.Ordinal);
        Assert.Equal("The power request that was stuck", power[3]);

        var watchdog = BugChecks.ParameterNotes(0x133, [0, 501, 500, 0]);
        Assert.Equal("Time it ran: 501 ticks", watchdog[1]);

        var service = BugChecks.ParameterNotes(0x3B, [0xC0000005, 0, 0, 0]);
        Assert.Equal("Exception: 0xC0000005 access violation", service[0]);

        var irql = BugChecks.ParameterNotes(0xD1, [0, 2, 8, 0]);
        Assert.Equal("Interrupt level (IRQL): 2", irql[1]);
        Assert.Equal("Access: execute", irql[2]);

        Assert.Equal("Stuck processor: #7", BugChecks.ParameterNotes(0x101, [0x18, 0, 0, 7])[3]);
        Assert.StartsWith("A page table page", BugChecks.ParameterNotes(0x1A, [0x41790, 0, 0, 0])[0], StringComparison.Ordinal);
    }
}
