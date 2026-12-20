using System.Globalization;

namespace SpaceDeck.Core.Stability;

/// <summary>
/// Windows stop codes (bug checks) by name, with a plain-English meaning and what their parameters say, for the
/// common ones. From Microsoft's bug check code reference
/// (https://learn.microsoft.com/windows-hardware/drivers/debugger/bug-check-code-reference2).
/// </summary>
public static class BugChecks
{
    private static readonly Dictionary<uint, (string Name, string Meaning)> Known = new()
    {
        [0x0A] = ("IRQL_NOT_LESS_OR_EQUAL", "A driver or the kernel touched memory it may not at that moment. Usually a driver bug; unstable RAM or overclock can cause it too."),
        [0x19] = ("BAD_POOL_HEADER", "Kernel memory was corrupted. Usually a driver; sometimes unstable RAM."),
        [0x1A] = ("MEMORY_MANAGEMENT", "Windows' memory manager found corrupted data. Often unstable RAM (XMP/EXPO, overclock, a bad module); sometimes a driver."),
        [0x1E] = ("KMODE_EXCEPTION_NOT_HANDLED", "A kernel-mode program caused an error it didn't handle. Usually a driver."),
        [0x24] = ("NTFS_FILE_SYSTEM", "The NTFS file system driver failed. Check the drive and its cable."),
        [0x3B] = ("SYSTEM_SERVICE_EXCEPTION", "An error while running a system call. Usually a driver (often graphics or anti-cheat); unstable RAM can cause it too."),
        [0x4E] = ("PFN_LIST_CORRUPT", "The memory manager's page list is corrupted. Often unstable RAM; sometimes a driver."),
        [0x50] = ("PAGE_FAULT_IN_NONPAGED_AREA", "Invalid memory was referenced. A driver, unstable RAM, or a failing drive."),
        [0x7A] = ("KERNEL_DATA_INPAGE_ERROR", "Kernel data couldn't be read back from the page file. Check the drive, its cable and the RAM."),
        [0x7E] = ("SYSTEM_THREAD_EXCEPTION_NOT_HANDLED", "A system thread caused an error it didn't handle. Usually a driver."),
        [0x7F] = ("UNEXPECTED_KERNEL_MODE_TRAP", "The CPU raised a trap the kernel couldn't handle. Hardware (CPU/RAM instability, overheating) or a driver."),
        [0x9F] = ("DRIVER_POWER_STATE_FAILURE", "A driver didn't finish a power change (sleep, wake, shutdown, a device powering down) in time."),
        [0xA0] = ("INTERNAL_POWER_ERROR", "The power manager hit a fatal error (sleep or hibernation)."),
        [0xB8] = ("ATTEMPTED_SWITCH_FROM_DPC", "A driver tried to wait while handling an interrupt, which isn't allowed. Usually a driver bug."),
        [0xBE] = ("ATTEMPTED_WRITE_TO_READONLY_MEMORY", "A driver tried to write to read-only memory."),
        [0xC2] = ("BAD_POOL_CALLER", "A driver made a bad kernel memory request."),
        [0xC5] = ("DRIVER_CORRUPTED_EXPOOL", "A driver corrupted kernel memory."),
        [0xD1] = ("DRIVER_IRQL_NOT_LESS_OR_EQUAL", "A driver touched invalid memory while running at a raised interrupt level. Almost always a driver (network, storage, graphics); the dump names it."),
        [0xE2] = ("MANUALLY_INITIATED_CRASH", "The crash was started on purpose (keyboard crash or debugger)."),
        [0xEA] = ("THREAD_STUCK_IN_DEVICE_DRIVER", "A device driver was stuck in an endless loop, usually waiting for the graphics card."),
        [0xEF] = ("CRITICAL_PROCESS_DIED", "A process Windows can't run without ended. Corrupted system files, a failing drive, or a driver."),
        [0xF4] = ("CRITICAL_OBJECT_TERMINATION", "A process or thread Windows can't run without ended. Often the system drive stopped responding."),
        [0xFC] = ("ATTEMPTED_EXECUTE_OF_NOEXECUTE_MEMORY", "A driver tried to run code from memory that isn't code."),
        [0x101] = ("CLOCK_WATCHDOG_TIMEOUT", "A CPU core stopped responding. Typical of an unstable CPU overclock or undervolt (too little voltage), sometimes firmware."),
        [0x109] = ("CRITICAL_STRUCTURE_CORRUPTION", "Kernel code or data was changed. A driver, or unstable RAM."),
        [0x113] = ("VIDEO_DXGKRNL_FATAL_ERROR", "The DirectX graphics kernel failed. Usually the graphics driver."),
        [0x116] = ("VIDEO_TDR_FAILURE", "The graphics card stopped responding and the driver couldn't reset it. Graphics driver, GPU overclock/undervolt, power or heat."),
        [0x117] = ("VIDEO_TDR_TIMEOUT_DETECTED", "The graphics card stopped responding in time."),
        [0x119] = ("VIDEO_SCHEDULER_INTERNAL_ERROR", "The graphics scheduler found a fatal problem. Usually the graphics driver."),
        [0x124] = ("WHEA_UNCORRECTABLE_ERROR", "The hardware reported an error it couldn't correct (CPU, cache, RAM or PCIe). Typical of an unstable overclock or undervolt, too little voltage, or heat. If it also happens at stock settings, the CPU, RAM or another part may be faulty; some Intel 13th/14th gen desktop CPUs have a known instability problem."),
        [0x12B] = ("FAULTY_HARDWARE_CORRUPTED_PAGE", "A single-bit error was found in memory. Usually a RAM problem."),
        [0x133] = ("DPC_WATCHDOG_VIOLATION", "A driver kept the CPU busy for too long at a high priority. Often storage (SSD firmware), graphics or network drivers."),
        [0x139] = ("KERNEL_SECURITY_CHECK_FAILURE", "The kernel found corrupted data. A driver, or unstable RAM."),
        [0x13A] = ("KERNEL_MODE_HEAP_CORRUPTION", "Kernel memory was corrupted. Usually a driver."),
        [0x154] = ("UNEXPECTED_STORE_EXCEPTION", "The memory compression store hit an error. Often the drive or RAM."),
    };

    /// <summary>
    /// The "_M" form of a stop code: Windows sets bit 0x10000000 on some codes (0x1000007E is 0x7E,
    /// SYSTEM_THREAD_EXCEPTION_NOT_HANDLED_M); the meaning and parameters are those of the plain code.
    /// </summary>
    private const uint MFlag = 0x10000000;

    /// <summary>The stop code's name ("WHEA_UNCORRECTABLE_ERROR"), or null when it isn't a known one.</summary>
    public static string? Name(uint code) =>
        Known.TryGetValue(code, out var entry) ? entry.Name
        : (code & MFlag) != 0 && Known.TryGetValue(code & ~MFlag, out var plain) ? plain.Name + "_M"
        : null;

    /// <summary>What the stop code usually means, in plain English, or null when it isn't a known one.</summary>
    public static string? Meaning(uint code) =>
        Known.TryGetValue(code, out var entry) ? entry.Meaning
        : (code & MFlag) != 0 && Known.TryGetValue(code & ~MFlag, out var plain) ? plain.Meaning
        : null;

    /// <summary>"0x0000009F" (the way Windows writes stop codes).</summary>
    public static string Hex(uint code) => string.Create(CultureInfo.InvariantCulture, $"0x{code:X8}");

    /// <summary>"0x0000009F DRIVER_POWER_STATE_FAILURE", or just the code when its name isn't known.</summary>
    public static string Title(uint code) => Name(code) is { } name ? $"{Hex(code)} {name}" : Hex(code);

    /// <summary>
    /// What each of the four parameters means for this stop code ("" where it says nothing useful). Only the codes
    /// whose parameters tell the user something are decoded.
    /// </summary>
    public static string[] ParameterNotes(uint code, IReadOnlyList<ulong> parameters)
    {
        ArgumentNullException.ThrowIfNull(parameters);
        var p = new ulong[4];
        for (var i = 0; i < 4 && i < parameters.Count; i++)
        {
            p[i] = parameters[i];
        }

        string[] notes = ["", "", "", ""];
        switch (Known.ContainsKey(code) ? code : code & ~MFlag)
        {
            case 0x124:
                notes[0] = $"Error source: {StabilityEvents.ErrorSourceName(p[0])}";
                notes[1] = "Address of the WHEA error record";
                if (p[0] == 0)
                {
                    // For a machine check the last two are the high and low halves of the bank's MCi_STATUS register.
                    notes[2] = "MCi_STATUS, high 32 bits";
                    notes[3] = "MCi_STATUS, low 32 bits";
                }

                break;

            case 0x9F:
                notes[0] = p[0] switch
                {
                    0x1 => "A device object was freed with a power request still pending",
                    0x2 => "A device completed a power request it didn't have",
                    0x3 => "A device held a power request too long (the device object and the stuck request follow)",
                    0x4 => "Timed out waiting to sync with Plug and Play during a power change",
                    0x500 => "A device held a power request too long (Windows 10+ form)",
                    _ => "Kind of failure",
                };
                if (p[0] == 0x4)
                {
                    notes[1] = string.Create(CultureInfo.InvariantCulture, $"Timeout: {p[1]} seconds");
                }
                else if (p[0] == 0x3)
                {
                    notes[1] = "The physical device object (the dump names its driver)";
                    notes[3] = "The power request that was stuck";
                }

                break;

            case 0x133:
                notes[0] = p[0] switch
                {
                    0 => "A single interrupt handler (DPC) ran longer than allowed",
                    1 => "The CPU spent too long at high priority in total (all DPCs together)",
                    _ => "Kind of watchdog",
                };
                if (p[0] == 0)
                {
                    notes[1] = string.Create(CultureInfo.InvariantCulture, $"Time it ran: {p[1]} ticks");
                    notes[2] = string.Create(CultureInfo.InvariantCulture, $"Time allowed: {p[2]} ticks");
                }

                break;

            case 0x1A:
                notes[0] = p[0] switch
                {
                    0x41790 => "A page table page was corrupted (often RAM)",
                    0x41792 => "A corrupted page table entry was found (often RAM)",
                    0x61941 => "The paging hierarchy is corrupted",
                    0x403 => "Page table and page list out of sync (often RAM)",
                    0x5003 => "The working set list is corrupted",
                    _ => "Kind of memory manager error",
                };
                break;

            case 0x3B or 0x1E or 0x7E:
                notes[0] = $"Exception: {ExceptionName(p[0])}";
                notes[1] = "Address of the instruction that failed";
                break;

            case 0xD1 or 0x0A:
                notes[0] = "Memory address that was referenced";
                notes[1] = string.Create(CultureInfo.InvariantCulture, $"Interrupt level (IRQL): {p[1]}");
                notes[2] = p[2] switch
                {
                    0 => "Access: read",
                    1 => "Access: write",
                    8 => "Access: execute",
                    _ => "Access type",
                };
                notes[3] = "Address of the instruction (inside the driver at fault)";
                break;

            case 0x50:
                notes[0] = "Memory address that was referenced";
                notes[1] = p[1] switch
                {
                    0 => "Access: read",
                    1 or 2 => "Access: write",
                    0x10 => "Access: execute",
                    _ => "Access type",
                };
                notes[2] = "Address of the instruction, if known";
                break;

            case 0xEF:
                notes[0] = "The process that died";
                break;

            case 0x101:
                notes[0] = string.Create(CultureInfo.InvariantCulture, $"Timeout: {p[0]} clock ticks");
                notes[2] = "The stuck processor's control block";
                notes[3] = string.Create(CultureInfo.InvariantCulture, $"Stuck processor: #{p[3]}");
                break;

            case 0x116 or 0x117:
                notes[1] = "Address inside the graphics driver";
                break;
        }

        return notes;
    }

    /// <summary>An NTSTATUS exception code in words, for the common ones ("0xC0000005 access violation").</summary>
    public static string ExceptionName(ulong code) => (code & 0xFFFFFFFF) switch
    {
        0xC0000005 => "0xC0000005 access violation",
        0x80000003 => "0x80000003 breakpoint",
        0x80000004 => "0x80000004 single step",
        0xC000001D => "0xC000001D illegal instruction",
        0xC0000094 => "0xC0000094 integer divide by zero",
        0xC0000096 => "0xC0000096 privileged instruction",
        0xC0000409 => "0xC0000409 stack buffer overrun",
        0xC0000420 => "0xC0000420 assertion failure",
        var other => string.Create(CultureInfo.InvariantCulture, $"0x{other:X8}"),
    };
}
