using System.IO.Pipes;
using System.Text;
using SpaceDeck.Integrations.FanControl;

namespace SpaceDeck.Collector.Tests;

/// <summary>What SpaceDeck runs to switch a FanControl profile, and when it runs nothing. FanControl itself is never started.</summary>
public sealed class FanControlSwitcherTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("spacedeck-switch-").FullName;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private static FanControlConfig Config(string path) => new(Path.GetFileNameWithoutExtension(path), path, DateTime.UnixEpoch, true);

    private string FileAt(string name)
    {
        var path = Path.Combine(_dir, name);
        File.WriteAllText(path, "{}");
        return path;
    }

    [Fact]
    public void AConfigThatIsGone_RunsNothing()
    {
        var install = new FanControlInstall(TestChild.ExePath, false, "test", IsConfigured: true);

        var result = FanControlSwitcher.Switch(install, Config(Path.Combine(_dir, "Quiet.json")));

        Assert.Equal(SwitchOutcome.Failed, result.Outcome);
        Assert.Contains("Quiet.json", result.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void AFanControlThatIsGone_IsAFailure_NotAnException()
    {
        var install = new FanControlInstall(Path.Combine(_dir, "FanControl.exe"), false, "test", IsConfigured: true);

        Assert.Equal(SwitchOutcome.Failed, FanControlSwitcher.Switch(install, Config(FileAt("Quiet.json"))).Outcome);
    }

    [Fact]
    public void AFanControlFoundBySpaceDeck_IsCheckedAgain_BeforeItIsRun()
    {
        if (!OperatingSystem.IsWindows())
        {
            return; // accounts and permissions are Windows'
        }

        // Below a link, which is never trusted.
        var real = Directory.CreateDirectory(Path.Combine(_dir, "real")).FullName;
        var link = Path.Combine(_dir, "link");
        if (!Links.TryJunction(link, real))
        {
            return; // a file system without links
        }

        try
        {
            File.WriteAllText(Path.Combine(real, "FanControl.exe"), "");
            var install = new FanControlInstall(Path.Combine(link, "FanControl.exe"), false, "known install folder");

            var result = FanControlSwitcher.Switch(install, Config(FileAt("Quiet.json")));

            Assert.Equal(SwitchOutcome.Failed, result.Outcome);
            Assert.Contains("wasn't run", result.Message, StringComparison.Ordinal);
        }
        finally
        {
            Directory.Delete(link);
        }
    }

    [Theory]
    [InlineData(true)] // next to the program: by its name, as FanControl's wiki says
    [InlineData(false)] // in a folder of its own: by its full path
    public async Task TheProfile_IsHandedOver_WithTheProgramsFolderAsTheCurrentOne(bool nextToTheProgram)
    {
        TestChild.ShareRuntime();
        var folder = Path.GetDirectoryName(TestChild.ExePath)!;
        var pipeName = $"spacedeck test {Guid.NewGuid():N}"; // with spaces, like many a profile
        var config = Path.Combine(nextToTheProgram ? folder : _dir, pipeName + ".json");
        await File.WriteAllTextAsync(config, "{}");
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
            await using var pipe = new NamedPipeServerStream(pipeName, PipeDirection.In, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
            var connected = pipe.WaitForConnectionAsync(timeout.Token);

            var result = FanControlSwitcher.Switch(new FanControlInstall(TestChild.ExePath, false, "test", IsConfigured: true), Config(config));

            Assert.True(result.Outcome is SwitchOutcome.Sent or SwitchOutcome.StartedWithConfig, result.Message); // which one: whether FanControl runs on this PC
            Assert.Contains(pipeName, result.Message, StringComparison.Ordinal);
            await connected;
            using var reader = new StreamReader(pipe, Encoding.UTF8);
            var told = (await reader.ReadToEndAsync(timeout.Token)).Split('\n');
            Assert.Equal(nextToTheProgram ? pipeName + ".json" : config, told[0]);
            Assert.Equal(folder, told[1], ignoreCase: true);
        }
        finally
        {
            File.Delete(config);
        }
    }
}

/// <summary>Links for tests, which Windows makes without administrator rights.</summary>
internal static class Links
{
    /// <summary>A junction (a symbolic link elsewhere). False on a file system without them.</summary>
    public static bool TryJunction(string path, string target)
    {
        if (!OperatingSystem.IsWindows())
        {
            Directory.CreateSymbolicLink(path, target);
            return true;
        }

        return MakeLink("/J", path, target);
    }

    /// <summary>A second name for a file (Windows).</summary>
    public static bool TryHardLink(string path, string target) => MakeLink("/H", path, target);

    private static bool MakeLink(string kind, string path, string target)
    {
        using var mklink = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("cmd.exe", $"/c mklink {kind} \"{path}\" \"{target}\"")
        {
            CreateNoWindow = true,
            UseShellExecute = false,
        })!;
        return mklink.WaitForExit(10_000) && mklink.ExitCode == 0;
    }
}
