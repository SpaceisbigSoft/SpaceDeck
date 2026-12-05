using System.Runtime.InteropServices;

namespace SpaceDeck.Sources.Lhm.SystemChecks;

/// <summary>
/// Stops Windows looking for DLLs on PATH or in the current folder, for the whole process.
/// </summary>
/// <remarks>
/// <para>LHM checks for vendor libraries by bare name (<c>nvapi64.dll</c>, <c>ControlLib.dll</c>, <c>Ftd2xx.dll</c>,
/// <c>nvml.dll</c>) with <c>LoadLibrary</c>, so Windows' standard search order applies: after the program folder and the
/// Windows folders it tries the current folder and every PATH folder. A folder on the machine PATH that normal users can
/// write to, or a shared folder an admin runs the CLI from, could then supply a DLL that runs as LocalSystem in the
/// collector or elevated in the CLI, on any PC without that vendor's driver. The real libraries are in System32.</para>
/// <para>After this call only the program folder and System32 are searched (plus folders added with
/// <c>AddDllDirectory</c>; SpaceDeck adds none). PawnIO isn't affected: LHM opens its driver as a device, not a DLL.
/// LHM's fallback for very old NVIDIA drivers loads <c>nvml.dll</c> by full path, which still works.</para>
/// </remarks>
public static class DllSearch
{
    // LOAD_LIBRARY_SEARCH_DEFAULT_DIRS: the program folder, System32 and AddDllDirectory folders; no PATH, no current folder.
    private const uint LoadLibrarySearchDefaultDirs = 0x00001000;

    /// <summary>Restricts the DLL search; call it first thing in <c>Main</c>, before LHM is touched.</summary>
    /// <returns><see langword="null"/> when the search is restricted, otherwise why it isn't (for the log).</returns>
    public static string? RestrictToProgramAndSystemFolders()
    {
        return SetDefaultDllDirectories(LoadLibrarySearchDefaultDirs)
            ? null
            : $"Windows refused to restrict the DLL search (error {Marshal.GetLastPInvokeError()}), so vendor DLLs may still be looked for on PATH.";
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetDefaultDllDirectories(uint directoryFlags);
}
