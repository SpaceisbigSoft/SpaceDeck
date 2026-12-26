using System.Diagnostics;
using System.Globalization;
using System.Numerics;
using System.Runtime.InteropServices;

namespace SpaceDeck.Collector.Polling;

/// <summary>
/// What another thread of this process is doing, for the log line about a stuck hardware read: Windows' thread state
/// (Ready = waiting for a core, Wait = a driver or lock), its CPU time and the cores it may run on (LibreHardwareMonitor
/// ties the thread to one core for many CPU reads). Never throws.
/// </summary>
internal static class ThreadProbe
{
    private const uint ThreadQueryLimitedInformation = 0x0800;

    /// <summary>The calling thread's Windows id; 0 where unknown.</summary>
    public static int CurrentNativeId() => OperatingSystem.IsWindows() ? unchecked((int)GetCurrentThreadId()) : 0;

    /// <summary>"Wait (Executive), CPU 1234 ms, priority 8, cores 0x20 (group 0)", or why it isn't known.</summary>
    /// <param name="time">To say when the look itself took long: then the state isn't of the moment of the log line.</param>
    public static string Describe(int nativeId, TimeProvider? time = null)
    {
        time ??= TimeProvider.System;
        var started = time.GetTimestamp();
        var text = Look(nativeId);
        var took = time.GetElapsedTime(started);
        return took < TimeSpan.FromSeconds(0.5) ? text : string.Create(CultureInfo.InvariantCulture, $"{text}, this look took {took.TotalSeconds:0.0} s");
    }

    /// <summary>The one processor the thread is tied to now; null when it may run on several or that isn't known.</summary>
    public static int? OnlyProcessor(int nativeId) =>
        nativeId != 0 && AffinityOf(nativeId) is { } affinity && BitOperations.IsPow2((ulong)affinity.Mask)
            ? (affinity.Group * 64) + BitOperations.TrailingZeroCount((ulong)affinity.Mask)
            : null;

    private static string Look(int nativeId)
    {
        if (nativeId == 0)
        {
            return "thread state unknown";
        }

        try
        {
            var cores = Affinity(nativeId); // first: the look below can take seconds itself, and the read goes on meanwhile
            using var process = Process.GetCurrentProcess();
            foreach (ProcessThread thread in process.Threads)
            {
                try
                {
                    if (thread.Id == nativeId)
                    {
                        return Describe(thread) + cores;
                    }
                }
                finally
                {
                    thread.Dispose();
                }
            }

            return "thread not found";
        }
        catch (Exception ex)
        {
            // Only a diagnostic: the thread may have ended, or Windows refused the look.
            return $"thread state unknown ({ex.GetType().Name})";
        }
    }

    private static string Describe(ProcessThread thread)
    {
        var state = thread.ThreadState;
        var text = state == System.Diagnostics.ThreadState.Wait ? $"{state} ({thread.WaitReason})" : state.ToString();
        return FormattableString.Invariant($"{text}, CPU {(long)thread.TotalProcessorTime.TotalMilliseconds} ms, priority {thread.CurrentPriority}");
    }

    private static string Affinity(int nativeId) =>
        AffinityOf(nativeId) is { } affinity ? FormattableString.Invariant($", cores 0x{(ulong)affinity.Mask:X} (group {affinity.Group})") : "";

    private static GroupAffinity? AffinityOf(int nativeId)
    {
        if (!OperatingSystem.IsWindows())
        {
            return null;
        }

        var handle = OpenThread(ThreadQueryLimitedInformation, false, unchecked((uint)nativeId));
        if (handle == IntPtr.Zero)
        {
            return null;
        }

        try
        {
            return GetThreadGroupAffinity(handle, out var affinity) ? affinity : null;
        }
        finally
        {
            CloseHandle(handle);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct GroupAffinity
    {
        public UIntPtr Mask;
        public ushort Group;
        public ushort Reserved0;
        public ushort Reserved1;
        public ushort Reserved2;
    }

    [DllImport("kernel32.dll")]
    private static extern uint GetCurrentThreadId();

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr OpenThread(uint desiredAccess, [MarshalAs(UnmanagedType.Bool)] bool inheritHandle, uint threadId);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetThreadGroupAffinity(IntPtr thread, out GroupAffinity affinity);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseHandle(IntPtr handle);
}
