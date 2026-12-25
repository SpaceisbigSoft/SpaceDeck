using System.Text.Json.Nodes;
using SpaceDeck.Core.Storage;

namespace SpaceDeck.Core.Tests;

/// <summary>What a restored backup may change on this PC, and what a saved one says about itself.</summary>
public class BackupTests
{
    private const string Mine = """
        {
          "Remote": { "Enabled": false, "Pin": "111111" },
          "Ntfy": { "Enabled": true, "Server": "https://ntfy.sh", "Topic": "my-topic", "AccessToken": "tk_mine" },
          "FanMaxRpm": { "fan": 1800 }, "PeakLearning": 1
        }
        """;

    private const string Theirs = """
        {
          "Remote": { "Enabled": true, "AllowControl": true },
          "Automation": { "Enabled": true, "HoldMinutes": 5 },
          "UpdateCheckEnabled": true,
          "Ntfy": { "Enabled": true, "Server": "https://other.example/" },
          "FanMaxRpm": { "fan": 3000, "pump": 2 }, "BarPeaks": { "clock": 6000 }, "PeakLearning": 0
        }
        """;

    private static RestoredSettings Restore(string backup, string? current, bool isOtherPc) =>
        RestoredSettings.From(backup, current, isOtherPc, () => "new-topic");

    private static JsonObject Parse(RestoredSettings settings) => JsonNode.Parse(settings.Json)!.AsObject();

    [Theory]
    [InlineData(Mine, true)]
    [InlineData(null, false)] // a new PC: its server is the default one
    public void AnotherPhoneServer_GetsNoAlerts_AndNoTopicOfThisPc(string? current, bool hasToken)
    {
        foreach (var isOtherPc in new[] { true, false }) // the PC's name in a backup proves nothing
        {
            var result = Restore(Theirs, current, isOtherPc);
            var phone = Parse(result)["Ntfy"]!;
            Assert.False((bool)phone["Enabled"]!);
            Assert.Equal("new-topic", (string?)phone["Topic"]);
            Assert.Null(phone["AccessToken"]);
            Assert.Equal(("https://other.example", hasToken, false), (result.PhoneServer, result.TokenDropped, result.NeedsNewTopic));
            Assert.Contains("https://other.example", result.Before(), StringComparison.Ordinal);
            Assert.Contains("Phone alerts are off", result.After(), StringComparison.Ordinal);
            Assert.DoesNotContain("phone alerts", string.Join(", ", result.TurnsOn), StringComparison.Ordinal);
        }
    }

    [Fact]
    public void ThisPcsOwnServer_AgainstTheDefaultOne_IsAnotherToo()
    {
        var own = Mine.Replace("https://ntfy.sh", "https://home.example", StringComparison.Ordinal);
        foreach (var backup in new[] { """{ "Ntfy": { "Enabled": true } }""", "{}" })
        {
            var phone = Parse(Restore(backup, own, false))["Ntfy"]!;
            Assert.DoesNotContain("my-topic", phone.ToJsonString(), StringComparison.Ordinal);
            Assert.DoesNotContain("tk_mine", phone.ToJsonString(), StringComparison.Ordinal);
            Assert.False((bool)phone["Enabled"]!);
        }
    }

    [Fact]
    public void TheSamePhoneServer_KeepsTheTopic_AndANewPcIsToldItsNewOne()
    {
        const string backup = """{ "Ntfy": { "Enabled": true, "Server": "https://NTFY.sh/" } }""";
        var result = Restore(backup, Mine, false);
        var phone = Parse(result)["Ntfy"]!;
        Assert.Equal((true, "my-topic", "tk_mine"), ((bool)phone["Enabled"]!, (string?)phone["Topic"], (string?)phone["AccessToken"]));
        Assert.Equal(("", ""), (result.Before(), result.After()));

        result = Restore(backup, null, true);
        Assert.True((bool)Parse(result)["Ntfy"]!["Enabled"]!);
        Assert.True(result.NeedsNewTopic);
        Assert.Contains("new topic", result.After(), StringComparison.Ordinal);
    }

    [Fact]
    public void AnotherPcsBackup_SwitchesNothingOn_AndBringsNoLearnedRanges()
    {
        var result = Restore(Theirs, Mine, true);
        var root = Parse(result);
        Assert.False((bool)root["Remote"]!["Enabled"]!);
        Assert.Null(root["Remote"]!["AllowControl"]);
        Assert.Equal("111111", (string?)root["Remote"]!["Pin"]);
        Assert.False((bool)root["Automation"]!["Enabled"]!);
        Assert.Equal(5, (int)root["Automation"]!["HoldMinutes"]!);
        Assert.False((bool)root["UpdateCheckEnabled"]!);
        Assert.Equal(3, result.LeftOff.Count);
        Assert.Contains("the network dashboard", result.After(), StringComparison.Ordinal);
        Assert.Equal("""{"fan":1800}""", root["FanMaxRpm"]!.ToJsonString());
        Assert.Equal(1, (int)root["PeakLearning"]!);
        Assert.False(root.ContainsKey("BarPeaks"));

        // Already on here: stays on.
        Assert.True((bool)Parse(Restore(Theirs, """{ "UpdateCheckEnabled": true }""", true))["UpdateCheckEnabled"]!);
    }

    [Fact]
    public void ThisPcsBackup_BringsEverythingBack_AndTheQuestionNamesWhatItTurnsOn()
    {
        var result = Restore(Theirs, Mine, false);
        var root = Parse(result);
        Assert.True((bool)root["Remote"]!["Enabled"]!);
        Assert.Equal(6000, (int)root["BarPeaks"]!["clock"]!);
        Assert.Empty(result.LeftOff);
        Assert.Equal(["the network dashboard", "automatic fan profiles", "the daily check for updates"], result.TurnsOn);
        Assert.Contains("This turns on: the network dashboard", result.Before(), StringComparison.Ordinal);
        Assert.DoesNotContain("another PC", result.Before(), StringComparison.Ordinal);
    }

    [Fact]
    public void ABackupsReport_NamesWhatIsNotInIt()
    {
        Assert.Equal("Saved a.zip (1 file).", new BackupReport("a.zip", 1, []).Text);
        var text = new BackupReport("a (2).zip", 5, [.. Enumerable.Range(1, 8).Select(i => $"n{i}")], "a.zip").Text;
        Assert.Contains("Not in it: n1; n2; n3; n4; n5; n6; and 2 more.", text, StringComparison.Ordinal);
        Assert.Contains("Your earlier a.zip was not replaced", text, StringComparison.Ordinal);
    }

    [Fact]
    public void AnIncompleteBackup_NeverTakesTheNameOfAnEarlierOne()
    {
        var path = Path.Combine("folder", "backup 1.0.zip");
        var second = Path.Combine("folder", "backup 1.0 (2).zip");
        Assert.Equal(path, BackupReport.PathFor(path, true, _ => true));
        Assert.Equal(path, BackupReport.PathFor(path, false, _ => false));
        Assert.Equal(second, BackupReport.PathFor(path, false, p => p == path));
        Assert.Equal(Path.Combine("folder", "backup 1.0 (3).zip"), BackupReport.PathFor(path, false, p => p == path || p == second));
    }

    [Fact]
    public void PicturesAreNamed_AsTheUserKnowsThem()
    {
        const string name = "0123456789abcdef.gif";
        const string settings = """{ "CoolerScreens": [ { "MediaPath": "C:\\x\\screens\\0123456789abcdef.gif", "MediaName": "cat.gif" } ] }""";
        const string dashboard = """{ "name": "Main", "tiles": [ { "type": "Image", "media": "C:\\x\\screens\\0123456789abcdef.gif" } ] }""";
        Assert.Equal("\"cat.gif\"", BackupReport.NameOfMedia(name, ["{}", settings, dashboard]));
        Assert.Equal("a picture on the dashboard \"Main\"", BackupReport.NameOfMedia(name, [dashboard]));
        Assert.Equal(name, BackupReport.NameOfMedia(name, ["{}"]));
    }
}
