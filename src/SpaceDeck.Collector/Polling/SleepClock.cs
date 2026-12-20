using System.Diagnostics;
using System.Runtime.InteropServices;

namespace SpaceDeck.Collector.Polling;

/// <summary>How long the PC has been asleep, so the poll loop notices a resume even when it comes in the middle of a read.</summary>
internal static class SleepClock
{
    /// <summary>
    /// A number that grows by the time the PC spends in sleep or hibernation and stands still otherwise; only differences
    /// mean anything. Zero where Windows doesn't say.
    /// </summary>
    public static TimeSpan Asleep()
    {
        // The stopwatch runs on during sleep, the unbiased interrupt time (100 ns units) doesn't.
        if (!OperatingSystem.IsWindows() || !QueryUnbiasedInterruptTime(out var awake))
        {
            return TimeSpan.Zero;
        }

        return Stopwatch.GetElapsedTime(0) - TimeSpan.FromTicks((long)awake);
    }

    [DllImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool QueryUnbiasedInterruptTime(out ulong unbiasedTime);
}
