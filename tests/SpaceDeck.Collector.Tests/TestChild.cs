using System.Diagnostics;
using System.IO.Pipes;
using System.Text;
using SpaceDeck.Core.Model;
using SpaceDeck.Core.Protocol;

namespace SpaceDeck.Collector.Tests;

/// <summary>
/// This test program started as another one: the GPU reader (see <see cref="GpuReaderChildTests"/>) or FanControl (see
/// <see cref="FanControlSwitcherTests"/>). Neither can be given arguments of the test's own, so the reader is told by an
/// environment variable what to do.
/// </summary>
internal static class TestChild
{
    /// <summary>What the fake GPU reader does (a <see cref="Reader"/>); a program started without it ends at once.</summary>
    public const string ReaderVariable = "SPACEDECK_TEST_GPU_READER";

    /// <summary>Started with this and a folder: records there, a reading every few milliseconds, until it is ended.</summary>
    public const string CrashRingArgument = "--crash-ring";

    /// <summary>The time of the crash recorder's first reading; the others are a second apart.</summary>
    public const long RingStart = 1_796_418_600_000;

    public enum Reader
    {
        /// <summary>Answers every request: its process id, and how many requests it answered.</summary>
        Answers,

        /// <summary>Ends with exit code 3 at the third request.</summary>
        Crashes,

        /// <summary>Doesn't answer the third request, nor any after it.</summary>
        Stalls,

        /// <summary>Sends a catalog with one sensor more at the third request.</summary>
        Grows,

        /// <summary>Writes something that is no frame at the third request.</summary>
        WritesRubbish,

        /// <summary>Opens, but finds no GPU.</summary>
        FindsNoGpu,

        /// <summary>Answers every request with the same values: a driver that stopped answering.</summary>
        Frozen,
    }

    /// <summary>The full path of this program.</summary>
    public static string ExePath { get; } =
        Path.ChangeExtension(typeof(TestChild).Assembly.Location, OperatingSystem.IsWindows() ? ".exe" : null);

    /// <summary>Lets the child find the .NET the tests run on, also when that isn't installed in its usual place.</summary>
    public static void ShareRuntime()
    {
        const string variable = "DOTNET_ROOT";
        if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable(variable)))
        {
            // <root>/shared/Microsoft.NETCore.App/<version>/System.Private.CoreLib.dll
            var folder = Path.GetDirectoryName(typeof(object).Assembly.Location);
            Environment.SetEnvironmentVariable(variable, Path.GetFullPath(Path.Combine(folder!, "..", "..", "..")));
        }
    }

    private static int Main(string[] args)
    {
        if (args is ["-c", var config])
        {
            return ReportAsFanControl(config);
        }

        if (args is [CrashRingArgument, var folder])
        {
            return RecordUntilKilled(folder);
        }

        return Enum.TryParse<Reader>(Environment.GetEnvironmentVariable(ReaderVariable), out var reader) ? ReadGpus(reader) : 0;
    }

    /// <summary>Tells the test, over a pipe named like the config, what it was started with.</summary>
    private static int ReportAsFanControl(string config)
    {
        using var pipe = new NamedPipeClientStream(".", Path.GetFileNameWithoutExtension(config), PipeDirection.Out);
        pipe.Connect(10_000);
        pipe.Write(Encoding.UTF8.GetBytes($"{config}\n{Environment.CurrentDirectory}"));
        return 0;
    }

    private static int RecordUntilKilled(string folder)
    {
        using var recorder = new Stability.CrashRingRecorder(folder);
        recorder.SetSensors(new SensorCatalog(1, [], [new SensorInfo("t", "h", "Temperature", SensorKind.Temperature, "°C", "fake", null)]));
        for (var i = 0; i < Stability.CrashRingRecorder.Slots; i++) // never past the end of the ring
        {
            recorder.Append(RingStart + (i * 1000L), [i]);
            Thread.Sleep(20);
        }

        Thread.Sleep(30_000); // the test ends it long before; without the test it ends by itself
        return 0;
    }

    /// <summary>The catalog of the fake reader: one card, its id like LibreHardwareMonitor's.</summary>
    private static SensorCatalog Catalog(int version, int sensors) => new(version,
        [new HardwareInfo("lhm:/gpu-fake/0", "Fake GPU", HardwareKind.Gpu, null, "lhm")],
        [.. Enumerable.Range(0, sensors).Select(i => new SensorInfo($"lhm:/gpu-fake/0/load/{i}", "lhm:/gpu-fake/0", $"Load {i}", SensorKind.Load, "%", "lhm", null))]);

    private static int ReadGpus(Reader reader)
    {
        using var output = Console.OpenStandardOutput();
        using var input = Console.OpenStandardInput();
        var catalog = reader switch
        {
            Reader.FindsNoGpu => new SensorCatalog(1, [], []),
            Reader.Frozen => Catalog(1, 2) with { Sensors = [.. Catalog(1, 2).Sensors.Select((s, i) => i == 0 ? s with { Kind = SensorKind.Power, Unit = "W" } : s)] },
            _ => Catalog(1, 2),
        };
        FrameCodec.Write(output, new SourceStatusMessage([new SourceStatusEntry("lhm", SourceStatus.Ok, null)]));
        FrameCodec.Write(output, new CatalogMessage(catalog));

        for (var request = 1; input.ReadByte() >= 0; request++)
        {
            if (request >= 3)
            {
                switch (reader)
                {
                    case Reader.Crashes:
                        return 3;
                    case Reader.Stalls:
                        continue;
                    case Reader.WritesRubbish:
                        output.Write([0xFF, 0xFF, 0xFF, 0xFF]); // a length below zero
                        output.Flush();
                        continue;
                    case Reader.Grows when request == 3:
                        catalog = Catalog(2, 3);
                        FrameCodec.Write(output, new CatalogMessage(catalog));
                        break;
                }
            }

            float?[] values = reader == Reader.Frozen ? [120.5f, 97] : [.. new float?[] { Environment.ProcessId, request, 50 }.Take(catalog.Sensors.Count)];
            FrameCodec.Write(output, new ValuesMessage(catalog.Version, request, 0, values, values, values));
        }

        return 0; // the collector closed the input
    }

    /// <summary>True while a process with this id runs.</summary>
    public static bool IsRunning(int processId)
    {
        try
        {
            using var process = Process.GetProcessById(processId);
            return !process.HasExited;
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            return false;
        }
    }
}
