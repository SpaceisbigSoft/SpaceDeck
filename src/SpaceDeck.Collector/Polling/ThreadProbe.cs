using System.Diagnostics;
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
    public static string Describe(int nativeId)
    {
        if (nativeId == 0)
        {
            return "thread state unknown";
        }

        try
        {
            using var process = Process.GetCurrentProcess();
            foreach (ProcessThread thread in process.Threads)
            {
                try
                {
                    if (thread.Id == nativeId)
                    {
                        return Describe(thread) + Affinity(nativeId);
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

    private static string Affinity(int nativeId)
    {
        if (!OperatingSystem.IsWindows())
        {
            return "";
        }

        var handle = OpenThread(ThreadQueryLimitedInformation, false, unchecked((uint)nativeId));
        if (handle == IntPtr.Zero)
        {
            return "";
        }

        try
        {
            return GetThreadGroupAffinity(handle, out var affinity)
                ? FormattableString.Invariant($", cores 0x{(ulong)affinity.Mask:X} (group {affinity.Group})")
                : "";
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
