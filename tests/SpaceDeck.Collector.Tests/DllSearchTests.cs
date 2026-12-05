using System.Runtime.InteropServices;
using SpaceDeck.Sources.Lhm.SystemChecks;

namespace SpaceDeck.Collector.Tests;

public sealed class DllSearchTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "spacedeck-dll-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_dir))
            {
                Directory.Delete(_dir, recursive: true);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // A DLL the test loaded may still be mapped; the temp folder is cleaned up by Windows later.
        }
    }

    [Fact]
    public void Restrict_DllOnPathIsNotLoadedByBareName()
    {
        // A stand-in for a planted nvapi64.dll: a harmless Windows DLL copied under a made-up name into a PATH folder.
        Directory.CreateDirectory(_dir);
        const string name = "spacedeck-dll-search-probe.dll";
        var planted = Path.Combine(_dir, name);
        File.Copy(Path.Combine(Environment.SystemDirectory, "version.dll"), planted);
        var oldPath = Environment.GetEnvironmentVariable("PATH");
        Environment.SetEnvironmentVariable("PATH", _dir + Path.PathSeparator + oldPath);
        try
        {
            Assert.Null(DllSearch.RestrictToProgramAndSystemFolders());

            var byName = LoadLibrary(name);
            if (byName != IntPtr.Zero)
            {
                _ = FreeLibrary(byName);
            }

            Assert.Equal(IntPtr.Zero, byName);

            // The copy itself is loadable, so the bare-name miss above is the search order, not a bad file.
            var byFullPath = LoadLibrary(planted);
            Assert.NotEqual(IntPtr.Zero, byFullPath);
            _ = FreeLibrary(byFullPath);
        }
        finally
        {
            Environment.SetEnvironmentVariable("PATH", oldPath);
        }
    }

    [DllImport("kernel32.dll", EntryPoint = "LoadLibraryW", CharSet = CharSet.Unicode, SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern IntPtr LoadLibrary(string fileName);

    [DllImport("kernel32.dll", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool FreeLibrary(IntPtr module);
}
