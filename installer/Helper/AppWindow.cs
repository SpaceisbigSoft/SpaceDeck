using System;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace SpaceDeck.InstallHelper
{
    /// <summary>
    /// Ends SpaceDeck the way Windows does when it signs out: the app saves its windows and exits, also from the tray
    /// (a plain close message would only put it there).
    /// </summary>
    internal static class AppWindow
    {
        private const uint QueryEndSession = 0x0011, EndSession = 0x0016, AbortIfHung = 2;
        private static readonly IntPtr CloseApp = (IntPtr)1; // ENDSESSION_CLOSEAPP: for an update, Windows goes on

        public static void End(Process app)
        {
            var id = (uint)app.Id;
            EnumWindows((window, _) =>
            {
                GetWindowThreadProcessId(window, out var owner);
                if (owner == id
                    && SendMessageTimeout(window, QueryEndSession, IntPtr.Zero, CloseApp, AbortIfHung, 5000, out var agrees) != IntPtr.Zero
                    && agrees != IntPtr.Zero)
                {
                    SendMessageTimeout(window, EndSession, (IntPtr)1, CloseApp, AbortIfHung, 5000, out agrees);
                }

                return true;
            }, IntPtr.Zero);
        }

        private delegate bool WindowFound(IntPtr window, IntPtr parameter);

        [DllImport("user32.dll")]
        private static extern bool EnumWindows(WindowFound found, IntPtr parameter);

        [DllImport("user32.dll")]
        private static extern uint GetWindowThreadProcessId(IntPtr window, out uint processId);

        [DllImport("user32.dll", EntryPoint = "SendMessageTimeoutW")]
        private static extern IntPtr SendMessageTimeout(IntPtr window, uint message, IntPtr wParam, IntPtr lParam, uint flags, uint timeout, out IntPtr result);
    }
}
