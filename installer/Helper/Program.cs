using System;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Security.Principal;
using System.Threading;

namespace SpaceDeck.InstallHelper
{
    /// <summary>
    /// Closes the app and asks the collector service to stop its GPU reader, before Windows Installer looks for files in use. Its
    /// Restart Manager would ask about the app, can't close the reader (another session) and would want the PC restarted, although
    /// stopping the service ends it before any file is replaced. Nothing is saved: the service that is started afterwards reads
    /// the graphics card again. Whatever goes wrong, the installation goes on: at worst Windows asks as it did before.
    /// </summary>
    internal static class Program
    {
        private const string App = "SpaceDeck", Reader = "SpaceDeck.GpuHost";

        /// <summary>Holds the app's path while it was this program that closed it.</summary>
        private static string AppMark => Path.Combine(Path.GetTempPath(), "SpaceDeck.App.closed");

        /// <summary>There while it was this program that stopped the reader: one the user has switched off stays off.</summary>
        private static string ReaderMark => Path.Combine(Path.GetTempPath(), "SpaceDeck.GpuReader.paused");

        private static int Main(string[] args)
        {
            if (args.Length == 1 && args[0] == "close")
            {
                Try(CloseApp);
                Try(PauseReader);
            }
            else if (args.Length == 1 && args[0] == "reopen")
            {
                Try(ResumeReader);
                Try(ReopenApp);
            }

            return 0;
        }

        /// <summary>No service, no permission, an older one that doesn't know the switch: nothing to do about it here.</summary>
        private static void Try(Action step)
        {
            try
            {
                step();
            }
            catch (Exception)
            {
            }
        }

        private static void CloseApp()
        {
            File.Delete(AppMark);
            var session = Process.GetCurrentProcess().SessionId;
            foreach (var app in Process.GetProcessesByName(App).Where(p => p.SessionId == session))
            {
                using (app)
                {
                    var path = app.MainModule.FileName;
                    AppWindow.End(app);
                    if (app.WaitForExit(10000))
                    {
                        File.WriteAllText(AppMark, path);
                    }
                }
            }
        }

        private static void ReopenApp()
        {
            if (!File.Exists(AppMark))
            {
                return;
            }

            var path = File.ReadAllText(AppMark);
            File.Delete(AppMark);
            using (var user = WindowsIdentity.GetCurrent())
            {
                // Never with an administrator's rights, which it doesn't have otherwise either.
                if (File.Exists(path) && !new WindowsPrincipal(user).IsInRole(WindowsBuiltInRole.Administrator))
                {
                    Process.Start(new ProcessStartInfo(path) { UseShellExecute = true, WorkingDirectory = Path.GetDirectoryName(path) })?.Dispose();
                }
            }
        }

        private static void PauseReader()
        {
            File.Delete(ReaderMark);
            if (IsReading())
            {
                File.WriteAllText(ReaderMark, "");
                Send(GpuFrame.For(isOn: false), () => !IsReading());
            }
        }

        private static void ResumeReader()
        {
            if (File.Exists(ReaderMark))
            {
                File.Delete(ReaderMark);
                Send(GpuFrame.For(isOn: true), IsReading);
            }
        }

        private static bool IsReading()
        {
            var found = Process.GetProcessesByName(Reader);
            foreach (var process in found)
            {
                process.Dispose();
            }

            return found.Length > 0;
        }

        private static void Send(byte[] frame, Func<bool> isDone)
        {
            // The service must see who asks (docs/PROTOCOL.md, Permissions), but can't act as that user.
            using (var pipe = new NamedPipeClientStream(".", "SpaceDeck", PipeDirection.InOut, PipeOptions.Asynchronous, TokenImpersonationLevel.Identification))
            {
                pipe.Connect(3000);
                Drain(pipe); // it says hello first and waits until that is read
                pipe.Write(frame, 0, frame.Length);
                pipe.Flush();
                for (var watch = Stopwatch.StartNew(); watch.Elapsed < TimeSpan.FromSeconds(15) && !isDone();)
                {
                    Thread.Sleep(100);
                }
            }
        }

        private static async void Drain(Stream pipe)
        {
            try
            {
                var buffer = new byte[65536];
                while (await pipe.ReadAsync(buffer, 0, buffer.Length).ConfigureAwait(false) > 0)
                {
                }
            }
            catch (Exception)
            {
                // The pipe was closed.
            }
        }
    }
}
