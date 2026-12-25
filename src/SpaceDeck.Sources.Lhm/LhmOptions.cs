namespace SpaceDeck.Sources.Lhm;

/// <summary>Which hardware groups LibreHardwareMonitor should open.</summary>
public sealed record LhmOptions
{
    public bool Cpu { get; init; } = true;
    public bool Gpu { get; init; } = true;
    public bool Motherboard { get; init; } = true;
    public bool Memory { get; init; } = true;
    /// <summary>
    /// USB fan/pump controllers and AIOs LHM knows about (Corsair, NZXT, Aquacomputer…).
    /// Off by default: these are USB devices that FanControl (or vendor software) may already own,
    /// and two programs talking to the same controller can interfere. Motherboard fan headers are
    /// read through <see cref="Motherboard"/> and are safe to share.
    /// </summary>
    public bool Controller { get; init; }

    /// <summary>
    /// Read the memory modules' temperatures. They sit on the SMBus, whose lock LibreHardwareMonitor shares with other
    /// programs and waits for without a limit. Off: the modules stay listed and their temperature reads blank.
    /// </summary>
    public bool MemoryTemperatures { get; init; } = true;

    public bool Psu { get; init; } = true;
    public bool Battery { get; init; } = true;
    /// <summary>Off by default: SMART polling can wake sleeping HDDs.</summary>
    public bool Storage { get; init; }
    public bool Network { get; init; }

    /// <summary>
    /// List and read GPUs only: the GPU reader process (<c>docs/GPU-READER.md</c>), which keeps NVIDIA's NVML out of the
    /// collector. Opens the GPU group whatever <see cref="Gpu"/> says, and the CPU group too, because LHM adds Intel's
    /// integrated GPU only when that group is open; the CPU's own sensors are neither read nor listed (the collector
    /// reads them). The other groups follow their own settings, so turn them off.
    /// </summary>
    public bool GpusOnly { get; init; }

    /// <summary>File that remembers how many memory modules had a temperature (<see cref="MemoryModulesSeen"/>); null for none.</summary>
    public string? MemoryModulesFile { get; init; }

    /// <summary>Something the user should know about how this source was set up, added to its status message; null for nothing.</summary>
    public string? Note { get; init; }
}
