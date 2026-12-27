using System;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Security.Principal;
using System.Threading;

namespace SpaceDeck.InstallHelper
{
    /// <summary>
    /// Asks the collector service to stop its GPU reader before Windows Installer looks for files in use. Its Restart Manager
    /// can't close that program (another session) and would ask for a restart of the PC, although stopping the service ends it
    /// before any file is replaced. Nothing is saved: the service that is started afterwards reads the graphics card again.
    /// Whatever goes wrong, the installation goes on: at worst Windows asks as it did before.
    /// </summary>
    internal static class Program
    {
        private const string Reader = "SpaceDeck.GpuHost";
        private static readonly TimeSpan Limit = TimeSpan.FromSeconds(15);

        /// <summary>There while it was this program that stopped the reader: one the user has switched off stays off.</summary>
        private static string Mark => Path.Combine(Path.GetTempPath(), "SpaceDeck.GpuReader.paused");

        private static int Main(string[] args)
        {
            try
            {
                if (args.Length == 1 && args[0] == "pause")
                {
                    File.Delete(Mark);
                    if (IsReading())
                    {
                        File.WriteAllText(Mark, "");
                        Send(GpuFrame.For(isOn: false), () => !IsReading());
                    }
                }
                else if (args.Length == 1 && args[0] == "resume" && File.Exists(Mark))
                {
                    File.Delete(Mark);
                    Send(GpuFrame.For(isOn: true), IsReading);
                }
            }
            catch (Exception)
            {
                // No service, no permission, an older one that doesn't know the switch: nothing to do about it here.
            }

            return 0;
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
                for (var watch = Stopwatch.StartNew(); watch.Elapsed < Limit && !isDone();)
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
