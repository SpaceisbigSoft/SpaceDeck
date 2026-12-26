using System.Diagnostics;
using System.Text;
using SpaceDeck.Core.Model;
using SpaceDeck.Core.Replay;

namespace SpaceDeck.Collector.Tests;

/// <summary>
/// spacedeck-cli run as the program it is, with what a user may type (Windows only: elsewhere the tests do nothing). Only
/// commands that don't open the hardware.
/// </summary>
public sealed class CliTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("spacedeck-cli-").FullName;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private static async Task<(int ExitCode, string Output, string Error)> RunAsync(params string[] args)
    {
        TestChild.ShareRuntime();
        var start = new ProcessStartInfo(Path.Combine(AppContext.BaseDirectory, OperatingSystem.IsWindows() ? "spacedeck-cli.exe" : "spacedeck-cli"), args)
        {
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
        };
        using var process = Process.Start(start)!;
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        try
        {
            var output = process.StandardOutput.ReadToEndAsync(timeout.Token);
            var error = process.StandardError.ReadToEndAsync(timeout.Token);
            await process.WaitForExitAsync(timeout.Token);
            return (process.ExitCode, await output, await error);
        }
        finally
        {
            if (!process.HasExited)
            {
                process.Kill();
            }
        }
    }

    [Fact]
    public async Task WhatCantBeUnderstood_IsSaid_WithExitCode2()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        var runs = await Task.WhenAll(
            RunAsync("--pipe", "connect", "wach"), // the value of an option isn't the command
            RunAsync("diff", "only-one.json"),
            RunAsync("screen-test", "--fps", "0", "--hardware", "lianli:/LianLi/0"),
            RunAsync("screen-test", "--quality", "high", "--hardware", "lianli:/LianLi/0"),
            RunAsync("screen-test"));

        Assert.All(runs, run => Assert.Equal(2, run.ExitCode));
        Assert.Contains("Unknown command 'wach'", runs[0].Error, StringComparison.Ordinal);
        Assert.Contains("fancontrol switch <name>", runs[0].Output, StringComparison.Ordinal); // and what there is
        Assert.Contains("diff <before.json> <after.json>", runs[1].Error, StringComparison.Ordinal);
        Assert.Contains("--fps", runs[2].Error, StringComparison.Ordinal);
        Assert.Contains("--quality", runs[3].Error, StringComparison.Ordinal);
        Assert.Contains("--hardware", runs[4].Error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Diff_SaysByItsExitCode_WhetherSensorsAreGone()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        var before = Recording("before.sdrec", "Package", "Core");
        var after = Recording("after.sdrec", "Package");

        var runs = await Task.WhenAll(
            RunAsync("diff", before, before),
            RunAsync("diff", before, after),
            RunAsync("diff", before, Path.Combine(_dir, "missing.sdrec")));

        Assert.Equal([0, 3, 1], runs.Select(r => r.ExitCode));
        Assert.Contains("Core", runs[1].Output, StringComparison.Ordinal);
        Assert.NotEqual("", runs[2].Error.Trim());
    }

    [Fact]
    public async Task FanControl_ListsTheProfiles_AndRefusesOnesThatArentThere()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        var exe = Path.Combine(_dir, "FanControl.exe");
        await File.WriteAllTextAsync(exe, "not a program: nothing here may start it");
        Directory.CreateDirectory(Path.Combine(_dir, "Configurations"));
        await File.WriteAllTextAsync(Path.Combine(_dir, "Configurations", "Very Quiet.json"), "{}");

        var runs = await Task.WhenAll(
            RunAsync("fancontrol", "--exe", exe),
            RunAsync("fancontrol", "switch", "--exe", exe),
            RunAsync("fancontrol", "switch", "Very", "Loud", "--exe", exe),
            RunAsync("fancontrol", "delete", "--exe", exe));

        Assert.Equal([0, 2, 1, 2], runs.Select(r => r.ExitCode));
        Assert.Contains("Very Quiet", runs[0].Output, StringComparison.Ordinal);
        Assert.Contains("'Very Loud'", runs[2].Error, StringComparison.Ordinal); // without quotes, as one name
        Assert.Contains("Very Quiet", runs[2].Error, StringComparison.Ordinal);
    }

    private string Recording(string name, params string[] sensors)
    {
        var path = Path.Combine(_dir, name);
        using var writer = new SensorRecordingWriter(File.Create(path));
        writer.WriteCatalog(new SensorCatalog(1,
            [new HardwareInfo("lhm:/cpu", "CPU", HardwareKind.Cpu, null, "lhm")],
            [.. sensors.Select(s => new SensorInfo($"lhm:/cpu/{s}", "lhm:/cpu", s, SensorKind.Temperature, "°C", "lhm", null))]));
        writer.WriteValues(1000, [.. sensors.Select(_ => (float?)50)]);
        return path;
    }
}
