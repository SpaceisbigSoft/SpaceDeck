using LibreHardwareMonitor.Hardware;
using SpaceDeck.Core.Formatting;
using SpaceDeck.Core.Model;
using SpaceDeck.Sources.Lhm.SystemChecks;

namespace SpaceDeck.Sources.Lhm;

/// <summary>
/// Sensor source backed by LibreHardwareMonitorLib, which reaches the hardware through the PawnIO driver.
/// </summary>
/// <remarks>Not thread-safe: call everything except the status properties from one thread.</remarks>
public sealed class LhmSource : ISensorSource
{
    private readonly LhmOptions _options;
    private Computer? _computer;
    private ISensor[] _sensors = [];

    /// <summary>The device each of <see cref="_sensors"/> belongs to.</summary>
    private IHardware[] _owners = [];
    private readonly DeviceUpdater _devices;

    // Our own handles to the locks LHM shares with other programs (ChipLock); null when LHM has none.
    private ChipLock? _isaBusLock;
    private ChipLock? _ecLock;
    private ChipLock? _pciLock;
    private volatile bool _catalogDirty;
    private readonly Svi2Voltages _svi2 = new();

    // Every device (and sub-device) whose SensorAdded/SensorRemoved we listen to. LHM adds a sensor only once it has
    // read a value for it: a Super I/O chip whose first read was skipped (another program, such as FanControl, held
    // the ISA bus at that moment) gets its voltages, fans and temperatures a poll or two later. Without these events
    // the catalog built after the first read would miss them until the collector restarted.
    private readonly HashSet<IHardware> _watched = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<ISensor> _halvedBatteries = new(ReferenceEqualityComparer.Instance);
    private int _catalogVersion;
    private bool _disposed;

    // LHM looks for the motherboard's Super I/O chip (voltages, fans, board temperatures) once, when its motherboard
    // group opens. A collector restarted by Windows right after it crashed (2026-11-27: inside NVIDIA's NVML at logon)
    // opened without the chip, and a manual restart minutes later found it; FanControl reads the same chip, and a
    // look made while it is busy can come up empty. So a start without the chip looks again a few times.
    private readonly RedetectSchedule _superIoSchedule = new();
    private long _openedAt;
    private string? _notice;

    /// <summary>The PC resumed: look for a missing Super I/O chip once more at the next update.</summary>
    private bool _lookAfterResume;

    /// <summary>Turning the motherboard group back on failed (<see cref="RedetectMotherboard"/>); retried, shown until it works.</summary>
    private string? _motherboardProblem;
    private long _motherboardFailedAt;

    // PawnIO installed after this source opened: LHM uses the driver only from hardware opened after it is there, so it
    // is looked for again while missing, and once it is there the collector reopens the sources (WantsReopen).
    private long _pawnIoCheckedAt;

    // Status after Open, restored when Update works again after a failure (a device that glitched once).
    private SourceStatus _openStatus = SourceStatus.NotOpened;
    private string? _openStatusMessage;

    /// <summary>What <see cref="StatusMessage"/> says went wrong in reading; null while reading works.</summary>
    private string? _problem;

    // What nearly every PC has and this source didn't find (HardwareGaps), looked at while something is missing.
    private readonly MemoryModulesSeen _modulesSeen;
    private bool _cpuTemperatureSeen;
    private int _modules;
    private int _modulesInstalled;
    private string? _gaps;

    private readonly ClockStepWatch _clock = new();

    public LhmSource(LhmOptions? options = null)
    {
        _options = options ?? new LhmOptions();
        _modulesSeen = new MemoryModulesSeen(_options.MemoryModulesFile);
        _devices = new DeviceUpdater(type => type switch
        {
            HardwareType.SuperIO => _isaBusLock,
            HardwareType.EmbeddedController => _ecLock,
            HardwareType.Cpu => _pciLock,
            _ => null,
        });
    }

    public string Name => LhmMapping.SourceName;

    /// <summary>The hardware groups this source opens.</summary>
    public LhmOptions Options => _options;

    // Set on the hardware thread, read on the poll thread: one snapshot, so a status never comes with another's message.
    private sealed record StatusSnapshot(SourceStatus Status, string? Message);

    private volatile StatusSnapshot _status = new(SourceStatus.NotOpened, null);

    public SourceStatus Status => _status.Status;

    public string? StatusMessage => _status.Message;

    public SensorCatalog Catalog { get; private set; } = SensorCatalog.Empty;

    /// <summary>Result of the PawnIO check made in <see cref="Open"/> (and again while it was missing).</summary>
    public PawnIoInfo? PawnIo { get; private set; }

    /// <summary>While PawnIO is missing it is looked for again this often (a quick query of the driver services).</summary>
    internal static readonly TimeSpan PawnIoRecheck = TimeSpan.FromSeconds(30);

    /// <summary>Turning the motherboard group back on after it failed is retried this often.</summary>
    internal static readonly TimeSpan MotherboardRetry = TimeSpan.FromSeconds(10);

    // Set on the hardware thread, read on the poll thread.
    private volatile bool _wantsReopen;

    public bool WantsReopen
    {
        get => _wantsReopen;
        private set => _wantsReopen = value;
    }

    /// <summary>Opens LibreHardwareMonitor (tests: one that fails).</summary>
    internal Action<Computer> OpenComputer { get; init; } = static computer => computer.Open();

    /// <summary>The devices it found (tests: made-up ones).</summary>
    internal Func<Computer, IEnumerable<IHardware>> HardwareOf { get; init; } = static computer => computer.Hardware;

    /// <summary>Looks for the PawnIO driver (tests).</summary>
    internal Func<PawnIoInfo> DetectPawnIo { get; init; } = PawnIoDetector.Detect;

    /// <summary>Whether this process may use the driver (tests).</summary>
    internal Func<bool> IsElevated { get; init; } = Elevation.IsElevated;

    /// <summary>The clock (tests).</summary>
    internal TimeProvider Time { get; init; } = TimeProvider.System;

    /// <summary>After opening failed it is tried again this long after the first failure, then no more: each failed try can leave a little behind in LHM.</summary>
    internal RedetectSchedule OpenRetries { get; init; } = new([TimeSpan.FromSeconds(30), TimeSpan.FromMinutes(2), TimeSpan.FromMinutes(10)]);

    /// <summary>When opening first failed; null when it didn't, or a later try worked.</summary>
    private long? _openFailedAt;

    public void Open()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_computer is not null)
        {
            return;
        }

        // Check prerequisites first, but open regardless: GPU (vendor APIs) and some other
        // sensors still work without PawnIO or admin rights, and a partial view beats none.
        // The GPU reader needs neither: the collector's own source says what is missing without them.
        PawnIo = _options.GpusOnly ? null : DetectPawnIo();
        var elevated = _options.GpusOnly || IsElevated();

        if (!elevated)
        {
            SetStatus(SourceStatus.NotElevated, Join("Not running as administrator: motherboard, CPU and memory sensors will be missing.", _options.Note));
        }
        else if (PawnIo is { State: PawnIoState.NotInstalled })
        {
            SetStatus(SourceStatus.DriverMissing, Join(PawnIo.Detail, _options.Note));
        }
        else
        {
            SetStatus(SourceStatus.Ok, Join(PawnIo is { State: PawnIoState.Unknown } ? PawnIo.Detail : null,
                HardwareGaps.DescribeDriver(PawnIo?.Version), _options.Note));
        }

        _openStatus = Status;
        _openStatusMessage = StatusMessage;
        Computer? computer = null;
        try
        {
            computer = new Computer
            {
                IsCpuEnabled = _options.Cpu || _options.GpusOnly,
                IsGpuEnabled = _options.Gpu || _options.GpusOnly,
                IsMotherboardEnabled = _options.Motherboard,
                IsMemoryEnabled = _options.Memory,
                IsControllerEnabled = _options.Controller,
                IsPsuEnabled = _options.Psu,
                IsBatteryEnabled = _options.Battery,
                IsStorageEnabled = _options.Storage,
                IsNetworkEnabled = _options.Network,
            };

            computer.HardwareAdded += OnHardwareChanged;
            computer.HardwareRemoved += OnHardwareChanged;
            OpenComputer(computer);
            _computer = computer;
            _openedAt = Time.GetTimestamp();
            _pawnIoCheckedAt = _openedAt;
            if (_options.Motherboard)
            {
                _isaBusLock = OpenLock(ChipLock.IsaBus);
                _ecLock = OpenLock(ChipLock.EmbeddedController);
            }

            if (_options.Cpu && !_options.GpusOnly && HardwareOf(computer).Any(DeviceUpdater.IsAmdCpu))
            {
                _pciLock = OpenLock(ChipLock.PciBus);
            }

            if (PawnIo is { State: PawnIoState.Stopped })
            {
                PawnIo = DetectPawnIo(); // LHM starts it on demand: only one that still doesn't run now is a problem
            }

            _modulesInstalled = CountInstalledModules(computer);

            // Prime values so the first Read isn't all nulls.
            ReadDevices(computer);
            RebuildCatalog();
        }
        catch (Exception ex)
        {
            if (_computer is not null)
            {
                // Opened, but the first look at it failed: the next poll tries again and then clears this.
                _catalogDirty = true;
                _problem = ex.Message;
                SetStatus(SourceStatus.Error, $"Update failed: {ex.Message}");
                return;
            }

            if (computer is not null)
            {
                // Open itself failed: release whatever it did open (driver handles) rather than leak it.
                computer.HardwareAdded -= OnHardwareChanged;
                computer.HardwareRemoved -= OnHardwareChanged;
                Release(computer);
            }

            _openFailedAt ??= Time.GetTimestamp();
            SetStatus(SourceStatus.Error, $"LibreHardwareMonitor failed to open: {ex.Message}"
                + (OpenRetries.IsFinished ? " Try \"Restart sensors\" in Diagnostics, or restart the PC." : " Trying again shortly."));
        }
    }

    /// <summary>
    /// Lets go of what a computer whose Open threw did open. Its Close does nothing then, so it is opened once more with every
    /// group off, which works unless LHM's own start is what fails; closing it then closes the groups of the first try too.
    /// </summary>
    private static void Release(Computer computer)
    {
        try
        {
            computer.IsCpuEnabled = false;
            computer.IsGpuEnabled = false;
            computer.IsMotherboardEnabled = false;
            computer.IsMemoryEnabled = false;
            computer.IsControllerEnabled = false;
            computer.IsPsuEnabled = false;
            computer.IsBatteryEnabled = false;
            computer.IsStorageEnabled = false;
            computer.IsNetworkEnabled = false;
            computer.Open();
            computer.Close();
        }
        catch (Exception)
        {
            // Already failing; the open error is the one worth reporting.
        }
    }

    /// <summary>After a failed open: opens again when the next try is due.</summary>
    private void OpenAgainIfDue()
    {
        if (_disposed || _openFailedAt is not { } failedAt || !OpenRetries.IsDue(Time.GetElapsedTime(failedAt), missing: true))
        {
            return;
        }

        Open();
        _catalogDirty = _computer is not null; // the GPU reader sends the new catalog only when TryRefreshCatalog says so
        if (_computer is not null)
        {
            _openFailedAt = null;
        }

        _notice = Join(_computer is not null
            ? Join($"LibreHardwareMonitor opened on try {OpenRetries.Attempts + 1}.", _problem is null ? null : StatusMessage)
            : $"Try {OpenRetries.Attempts + 1} to open the hardware: {StatusMessage}", _notice);
    }

    public void Update()
    {
        if (_computer is null)
        {
            OpenAgainIfDue();
            return;
        }

        CheckPawnIoAgain();
        if (_options.Cpu && !_options.GpusOnly && !WantsReopen && _clock.WentBack(Time.GetUtcNow().UtcDateTime, Time.GetElapsedTime(_openedAt)))
        {
            WantsReopen = true;
            _notice = "The PC's clock was set back; reopening the hardware, or the processor's watts would stand still until the clock catches up.";
        }

        try
        {
            if (_motherboardProblem is not null)
            {
                RetryMotherboard(_computer);
            }
            else if (_options.Motherboard)
            {
                var missing = IsSuperIoMissing(_computer);
                var sinceOpen = Time.GetElapsedTime(_openedAt);
                var afterResume = _lookAfterResume && _superIoSchedule.IsDueAfterResume(sinceOpen, missing);
                _lookAfterResume = false;
                if (_superIoSchedule.IsDue(sinceOpen, missing) | afterResume)
                {
                    RedetectMotherboard(_computer);
                }
            }

            ReadDevices(_computer);
            _catalogDirty |= Voltages(_computer).Any(s => _svi2.IsBack(LhmMapping.SensorId(s), s.Name, s.Value));
            SetProblem(_motherboardProblem ?? _devices.Problem);
            LookForGaps(_computer);
        }
        catch (Exception ex)
        {
            // Not one device (those are handled one by one): keep polling and report until it works again. No sensor was
            // surely read, so all read blank: old values would look new.
            _devices.FailAll();
            SetProblem($"Update failed: {ex.Message}");
        }
    }

    /// <summary>The chip can come back from sleep differently (or FanControl held it at the first look): look once more.</summary>
    public void OnResumed() => _lookAfterResume = true;

    public string? CurrentDevice => _devices.CurrentDevice;

    public string? SlowDevices => _devices.SlowDevices;

    public bool TryRefreshCatalog()
    {
        if (!_catalogDirty || _computer is null)
        {
            return false;
        }

        RebuildCatalog();
        return true;
    }

    public string? TakeNotice()
    {
        var notice = _notice ?? _devices.TakeNotice();
        _notice = null;
        return notice;
    }

    public void Read(Span<SensorReading> into)
    {
        if (into.Length != _sensors.Length)
        {
            throw new ArgumentException($"Expected a span of {_sensors.Length} readings, got {into.Length}.", nameof(into));
        }

        for (var i = 0; i < _sensors.Length; i++)
        {
            var s = _sensors[i];
            // A device that failed still holds its last values: blank, not frozen.
            var value = _devices.IsBlank(_owners[i], s) ? null : s.Value;
            into[i] = _halvedBatteries.Contains(s)
                ? new SensorReading(BoardFixes.BatteryVolts(value), BoardFixes.BatteryVolts(s.Min), BoardFixes.BatteryVolts(s.Max))
                : new SensorReading(value, s.Min, s.Max);
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        foreach (var hw in _watched)
        {
            hw.SensorAdded -= OnSensorChanged;
            hw.SensorRemoved -= OnSensorChanged;
        }

        _watched.Clear();
        _isaBusLock?.Dispose();
        _ecLock?.Dispose();
        _pciLock?.Dispose();
        (_isaBusLock, _ecLock, _pciLock) = (null, null, null);
        if (_computer is not null)
        {
            _computer.HardwareAdded -= OnHardwareChanged;
            _computer.HardwareRemoved -= OnHardwareChanged;
            try
            {
                _computer.Close();
            }
            catch
            {
                // Closing during shutdown; nothing useful to do with a failure.
            }

            _computer = null;
        }
    }

    // A motherboard without Super I/O sub-hardware: the chip wasn't found (or the board has none LHM knows). No
    // motherboard at all counts too: LHM always lists one while the group is on, so the group failed to open.
    private static bool IsSuperIoMissing(Computer computer) =>
        !computer.Hardware.Any(h => h.HardwareType == HardwareType.Motherboard)
        || computer.Hardware.Any(h => h.HardwareType == HardwareType.Motherboard
            && !h.SubHardware.Any(s => s.HardwareType == HardwareType.SuperIO));

    // Turning the motherboard group off and on makes LHM open a new one, which looks for the chip again. The
    // identifiers are the same, so sensor ids, dashboards and history carry on; the catalog is rebuilt as the
    // hardware comes back (HardwareAdded), and the chip's sensors appear after its first reads (SensorAdded).
    private void RedetectMotherboard(Computer computer)
    {
        computer.IsMotherboardEnabled = false;
        _catalogDirty = true;
        if (!TryMotherboardOn(computer))
        {
            return;
        }

        var found = !IsSuperIoMissing(computer);
        _notice = found
            ? $"The motherboard's Super I/O chip was missing; found it on look {_superIoSchedule.Attempts}."
            : _superIoSchedule.IsFinished
                ? $"The motherboard's Super I/O chip is still missing after {_superIoSchedule.Attempts} looks; motherboard voltages, fans and temperatures stay missing until sensors are restarted (or this board has none LibreHardwareMonitor supports)."
                : $"The motherboard's Super I/O chip is missing; looked again ({_superIoSchedule.Attempts}), will look once more later.";
    }

    /// <summary>
    /// Turns the motherboard group back on. If that throws, LHM leaves it off (it sets its flag only once the group is
    /// open), so the board's sensors would be gone with nothing on screen: the error stays in the status, and
    /// <see cref="RetryMotherboard"/> tries again until it works.
    /// </summary>
    private bool TryMotherboardOn(Computer computer)
    {
        try
        {
            computer.IsMotherboardEnabled = true;
            return true;
        }
        catch (Exception ex)
        {
            _motherboardFailedAt = Time.GetTimestamp();
            if (_motherboardProblem is null)
            {
                _notice = $"Turning the motherboard group back on failed, retrying every {MotherboardRetry.TotalSeconds:0} s: {ex}"; // logged once
            }

            _motherboardProblem = $"Motherboard sensors are off: turning them back on failed ({ex.Message}). Trying again.";
            return false;
        }
    }

    private void RetryMotherboard(Computer computer)
    {
        if (Time.GetElapsedTime(_motherboardFailedAt) < MotherboardRetry || !TryMotherboardOn(computer))
        {
            return;
        }

        _motherboardProblem = null;
        _catalogDirty = true;
        _notice = "The motherboard group is on again.";
    }

    /// <summary>While PawnIO is missing (or doesn't run), looks for it every <see cref="PawnIoRecheck"/>; once there, asks to be reopened.</summary>
    private void CheckPawnIoAgain()
    {
        // Installed but not running at the start: also looked at again, while there is no processor temperature.
        var stopped = _openStatus == SourceStatus.Ok && !_cpuTemperatureSeen && PawnIo is { State: PawnIoState.Stopped };
        if ((_openStatus != SourceStatus.DriverMissing && !stopped) || WantsReopen
            || Time.GetElapsedTime(_pawnIoCheckedAt) < PawnIoRecheck)
        {
            return;
        }

        _pawnIoCheckedAt = Time.GetTimestamp();
        var pawnIo = DetectPawnIo();
        if (stopped)
        {
            if (pawnIo.State == PawnIoState.Running)
            {
                PawnIo = pawnIo;
                WantsReopen = true;
                _notice = "The PawnIO driver runs now; reopening the hardware to read it.";
            }

            return;
        }

        if (pawnIo.State is PawnIoState.Running or PawnIoState.Stopped)
        {
            PawnIo = pawnIo;
            WantsReopen = true;
            _openStatusMessage = "PawnIO was just installed: SpaceDeck starts reading with it within a minute.";
            if (_problem is null)
            {
                SetStatus(_openStatus, _openStatusMessage);
            }

            _notice = "The PawnIO driver is installed now; reopening the hardware to read it.";
        }
    }

    /// <summary>The top-level hardware this source reads and lists: all of it, or only the GPUs (<see cref="LhmOptions.GpusOnly"/>).</summary>
    private IEnumerable<IHardware> Roots(Computer computer) =>
        _options.GpusOnly
            ? HardwareOf(computer).Where(h => LhmMapping.ToHardwareKind(h.HardwareType) == HardwareKind.Gpu)
            : HardwareOf(computer);

    private void OnHardwareChanged(IHardware hardware) => _catalogDirty = true;

    private void OnSensorChanged(ISensor sensor) => _catalogDirty = true;

    private void SetStatus(SourceStatus status, string? message) => _status = new StatusSnapshot(status, message);

    private void ReadDevices(Computer computer) =>
        _devices.Update(Roots(computer), _options.MemoryTemperatures ? null : IsMemoryModule);

    /// <summary>A memory module (<c>/memory/dimm/0</c>), not the memory load. Reading one only refreshes its temperature.</summary>
    internal static bool IsMemoryModule(IHardware hardware) =>
        hardware.Identifier?.ToString().StartsWith("/memory/dimm/", StringComparison.Ordinal) == true;

    /// <summary>Shows what goes wrong, or the status from <see cref="Open"/> again once nothing does.</summary>
    private void SetProblem(string? problem)
    {
        if (problem == _problem)
        {
            return;
        }

        _problem = problem;
        if (problem is null)
        {
            SetStatus(_openStatus, Join(_openStatusMessage, _gaps));
        }
        else
        {
            SetStatus(SourceStatus.Error, problem);
        }
    }

    private ChipLock? OpenLock(string name)
    {
        var chipLock = ChipLock.TryOpen(name, out var problem);
        if (chipLock is null)
        {
            _notice = Join(_notice, $"The lock {name} can't be opened ({problem}), so a reading of its chip may be old while another program uses the chip.");
        }

        return chipLock;
    }

    private static string? Join(params string?[] sentences)
    {
        var said = string.Join(" ", sentences.Where(s => !string.IsNullOrEmpty(s)));
        return said.Length == 0 ? null : said;
    }

    /// <summary>
    /// The source works, but a processor temperature, the board's chip or memory modules are missing: says so in the status
    /// message. Not without the driver or administrator rights: then the status names the reason already.
    /// </summary>
    private void LookForGaps(Computer computer)
    {
        var open = Time.GetElapsedTime(_openedAt);
        if (_options.GpusOnly || _openStatus != SourceStatus.Ok)
        {
            return;
        }

        _cpuTemperatureSeen |= !_options.Cpu || CountTemperatures((h, _) => h.HardwareType == HardwareType.Cpu) > 0;
        var before = 0;
        if (_options is { Memory: true, MemoryTemperatures: true })
        {
            if (_modules == 0 || _modules < _modulesSeen.Count)
            {
                _modules = Math.Max(_modules, CountTemperatures(IsModuleTemperature));
            }

            if (open >= HardwareGaps.MemorySettledAfter)
            {
                // Counted once more here, for modules that came after the first; and one taken out isn't missing.
                _modules = Math.Max(_modules, CountTemperatures(IsModuleTemperature));
                before = _modulesInstalled > 0 ? Math.Min(_modulesSeen.Count, _modulesInstalled) : _modulesSeen.Count;
                _modulesSeen.Set(Math.Max(_modules, before));
            }
        }

        if (open < HardwareGaps.SettledAfter)
        {
            return;
        }

        var gaps = HardwareGaps.Describe(new HardwareFound(
            _cpuTemperatureSeen,
            PawnIo is { State: PawnIoState.Stopped },
            !_options.Motherboard || _motherboardProblem is not null || !IsSuperIoMissing(computer),
            computer.Hardware.SelectMany(h => h.SubHardware).Any(h => h.HardwareType == HardwareType.EmbeddedController),
            _modules,
            before));
        if (gaps == _gaps)
        {
            return;
        }

        _gaps = gaps;
        if (gaps is not null)
        {
            _notice = Join(_notice, gaps); // for the log too: a support question starts there
        }

        if (_problem is null)
        {
            SetStatus(_openStatus, Join(_openStatusMessage, gaps));
        }
    }

    private int CountTemperatures(Func<IHardware, ISensor, bool> which)
    {
        var count = 0;
        for (var i = 0; i < _sensors.Length; i++)
        {
            var sensor = _sensors[i];
            count += sensor.SensorType == SensorType.Temperature && sensor.Value is { } v && !float.IsNaN(v) && !_devices.IsBlank(_owners[i], sensor) && which(_owners[i], sensor) ? 1 : 0;
        }

        return count;
    }

    /// <summary>A memory module's own temperature is its first; the others are its fixed limits.</summary>
    private static bool IsModuleTemperature(IHardware hardware, ISensor sensor) => sensor.Index == 0 && IsMemoryModule(hardware);

    /// <summary>Memory modules in the PC by its BIOS; 0 when it doesn't say.</summary>
    private static int CountInstalledModules(Computer computer)
    {
        try
        {
            return computer.SMBios.MemoryDevices.Count(d => d.Size > 0);
        }
        catch (Exception)
        {
            return 0; // only makes the hint about missing modules less sure
        }
    }

    /// <summary>The processors' voltages, also those left out of the list.</summary>
    private static IEnumerable<ISensor> Voltages(Computer computer) => computer.Hardware.Where(h => h.HardwareType == HardwareType.Cpu)
        .SelectMany(h => h.Sensors).Where(s => s.SensorType == SensorType.Voltage);

    private void RebuildCatalog()
    {
        _catalogDirty = false;
        var hardware = new List<HardwareInfo>();
        var sensorInfos = new List<SensorInfo>();
        var sensors = new List<ISensor>();
        var owners = new List<IHardware>();
        var board = _computer!.Hardware.FirstOrDefault(h => h.HardwareType == HardwareType.Motherboard)?.Name;
        _halvedBatteries.Clear();

        void Walk(IHardware hw, string? parentId)
        {
            var hwId = LhmMapping.HardwareId(hw);
            var hwKind = LhmMapping.ToHardwareKind(hw.HardwareType);
            var hwName = DisplayNames.Sanitize(hw.Name, LhmMapping.FallbackName(hwKind));
            hardware.Add(new HardwareInfo(hwId, hwName, hwKind, parentId, Name));
            if (_watched.Add(hw))
            {
                hw.SensorAdded += OnSensorChanged;
                hw.SensorRemoved += OnSensorChanged;
            }

            foreach (var sensor in hw.Sensors.OrderBy(s => s.SensorType).ThenBy(s => s.Index))
            {
                // LHM keeps 24 h of every sensor's values by default (~0.5 MB per sensor at 1 Hz, shifted with
                // RemoveAt(0) once full). SpaceDeck keeps its own history, so turn LHM's off (zero also clears it).
                sensor.ValuesTimeWindow = TimeSpan.Zero;
                var kind = LhmMapping.ToSensorKind(sensor.SensorType);
                if (kind == SensorKind.Voltage && hwKind == HardwareKind.Cpu && _svi2.LeavesOut(LhmMapping.SensorId(sensor), sensor.Name, sensor.Value))
                {
                    continue;
                }

                var nominal = kind == SensorKind.Voltage ? VoltageRails.InferNominal(sensor.Name) : null;
                var sensorName = DisplayNames.Sanitize(sensor.Name, $"{kind} #{sensor.Index + 1}");
                sensorInfos.Add(new SensorInfo(LhmMapping.SensorId(sensor), hwId, sensorName, kind, Units.For(kind), Name, nominal));
                sensors.Add(sensor);
                owners.Add(hw);
                if (BoardFixes.IsHalvedBattery(board, sensor))
                {
                    _halvedBatteries.Add(sensor);
                }
            }

            foreach (var sub in hw.SubHardware)
            {
                Walk(sub, hwId);
            }
        }

        foreach (var hw in Roots(_computer!))
        {
            Walk(hw, null);
        }

        // Stop listening to devices that are gone (a re-detected motherboard replaces its old objects).
        var current = new HashSet<IHardware>(ReferenceEqualityComparer.Instance);
        void Collect(IHardware hw)
        {
            current.Add(hw);
            foreach (var sub in hw.SubHardware)
            {
                Collect(sub);
            }
        }

        foreach (var hw in Roots(_computer!))
        {
            Collect(hw);
        }

        foreach (var gone in _watched.Where(h => !current.Contains(h)).ToList())
        {
            gone.SensorAdded -= OnSensorChanged;
            gone.SensorRemoved -= OnSensorChanged;
            _watched.Remove(gone);
        }

        _devices.Keep(current);
        // Thread loads named as cores and repeated names ("D3D Copy" six times) get names that can be told apart.
        var named = SensorNameFixes.Apply(sensorInfos);
        var kept = WithoutReplacedLoads(named, owners);
        _sensors = [.. kept.Select(i => sensors[i])];
        _owners = [.. kept.Select(i => owners[i])];
        Catalog = new SensorCatalog(++_catalogVersion, hardware, kept.Count == named.Count ? named : [.. kept.Select(i => named[i])]);
    }

    /// <summary>
    /// The places of the sensors to list. Windows numbers a processor's threads from 0 again after each 64, and LibreHardwareMonitor
    /// makes the loads' ids of that number: with more threads several loads have one id. It writes only the last one's value, so
    /// the others would stay blank for ever, and nothing that goes by ids could tell them apart.
    /// </summary>
    private static List<int> WithoutReplacedLoads(IReadOnlyList<SensorInfo> sensors, List<IHardware> owners)
    {
        var last = new Dictionary<string, int>(StringComparer.Ordinal);
        for (var i = 0; i < sensors.Count; i++)
        {
            last[sensors[i].Id] = i;
        }

        return [.. Enumerable.Range(0, sensors.Count).Where(i => last[sensors[i].Id] == i || sensors[i].Kind != SensorKind.Load || owners[i].HardwareType != HardwareType.Cpu)];
    }
}
