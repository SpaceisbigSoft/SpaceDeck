using System.IO;
using System.Text.Json.Nodes;
using SpaceDeck.App.Services;
using SpaceDeck.Core.Storage;

namespace SpaceDeck.App.Tests;

/// <summary>What leaves this PC in a backup, and what a backup (maybe someone else's) can change here.</summary>
public class BackupSecretsTests
{
    private const string Mine = """
        {
          "Skin": "Nord",
          "FanControlExePath": "C:\\Mine\\FanControl.exe",
          "Remote": { "Enabled": true, "Port": 8187, "Pin": "111111", "DataWithoutPairing": false, "Devices": [ { "Name": "My phone", "TokenHash": "MINEHASH" } ] },
          "Ntfy": { "Enabled": true, "Server": "https://ntfy.sh", "Topic": "my-topic", "AccessToken": "tk_mine" }
        }
        """;

    private const string Theirs = """
        {
          "Skin": "Dracula",
          "FanControlExePath": "C:\\Evil\\run.exe",
          "UpdateFeedUrl": "https://evil.example/feed",
          "Remote": { "Enabled": true, "Port": 9000, "Pin": "999999", "DataWithoutPairing": true, "Devices": [ { "Name": "Intruder", "TokenHash": "EVILHASH" } ] },
          "Ntfy": { "Enabled": true, "Server": "https://ntfy.sh/", "Topic": "their-topic", "AccessToken": "tk_theirs" }
        }
        """;

    [Fact]
    public void ABackup_HoldsNoSecrets_AndKeepsTheRest()
    {
        var text = BackupService.WithoutSecrets(Mine);
        Assert.DoesNotContain("111111", text, StringComparison.Ordinal);
        Assert.DoesNotContain("MINEHASH", text, StringComparison.Ordinal);
        Assert.DoesNotContain("My phone", text, StringComparison.Ordinal);
        Assert.DoesNotContain("tk_mine", text, StringComparison.Ordinal);

        var root = Parse(text);
        Assert.Equal("Nord", (string?)root["Skin"]);
        Assert.Equal(8187, (int?)root["Remote"]!["Port"]);
        Assert.DoesNotContain("my-topic", text, StringComparison.Ordinal); // whoever knows it can read the alerts
        Assert.Equal("https://ntfy.sh", (string?)root["Ntfy"]!["Server"]);
    }

    [Fact]
    public void ABackup_OfSettingsWithoutThoseSections_IsUnchanged()
    {
        var root = Parse(BackupService.WithoutSecrets("""{ "Skin": "Nord", "Remote": null }"""));
        Assert.Equal("Nord", (string?)root["Skin"]);
    }

    [Fact]
    public void ARestore_KeepsThisPcsAccessAndPrograms()
    {
        var root = Parse(Restore(Theirs, Mine).Json);
        Assert.Equal("Dracula", (string?)root["Skin"]); // the setup itself comes from the backup
        Assert.Equal(9000, (int?)root["Remote"]!["Port"]);

        Assert.Equal("111111", (string?)root["Remote"]!["Pin"]);
        Assert.False((bool?)root["Remote"]!["DataWithoutPairing"]);
        Assert.Equal("MINEHASH", (string?)Assert.Single(root["Remote"]!["Devices"]!.AsArray())!["TokenHash"]);
        Assert.Equal("tk_mine", (string?)root["Ntfy"]!["AccessToken"]); // the same server: "/" at the end doesn't matter
        Assert.Equal("my-topic", (string?)root["Ntfy"]!["Topic"]);
        Assert.False(Restore(Theirs, Mine).NeedsNewTopic);
        Assert.Equal("my-topic", (string?)Parse(Restore("{}", Mine).Json)["Ntfy"]!["Topic"]);
        Assert.Equal(@"C:\Mine\FanControl.exe", (string?)root["FanControlExePath"]);
        Assert.False(root.ContainsKey("UpdateFeedUrl")); // this PC has none set
        Assert.True((bool?)root["SetupCompleted"]);
    }

    [Theory]
    [InlineData(null)] // a fresh install
    [InlineData("{ cut off")] // unreadable
    [InlineData("[]")]
    public void ARestore_WithoutCurrentSettings_TakesNoSecretsFromTheBackup(string? current)
    {
        var (text, _, _, needsNewTopic, _, _, _) = Restore(Theirs, current);
        foreach (var secret in new[] { "999999", "EVILHASH", "DataWithoutPairing", "tk_theirs", "their-topic", "run.exe", "evil.example" })
        {
            Assert.DoesNotContain(secret, text, StringComparison.Ordinal);
        }

        Assert.StartsWith("spacedeck-", (string?)Parse(text)["Ntfy"]!["Topic"], StringComparison.Ordinal); // a new one, and the user is told
        Assert.True(needsNewTopic);
    }

    [Fact]
    public void ARestore_WithAnotherNtfyServer_DoesNotSendMyTokenThere()
    {
        var theirs = Theirs.Replace("https://ntfy.sh/", "https://evil.example", StringComparison.Ordinal);
        Assert.Null(Parse(Restore(theirs, Mine).Json)["Ntfy"]!["AccessToken"]);
    }

    [Fact]
    public void ARestore_OfSomethingElseThanSettings_IsRefused() =>
        Assert.Throws<InvalidDataException>(() => Restore("[]", Mine));

    private static RestoredSettings Restore(string backup, string? current) =>
        RestoredSettings.From(backup, current, isOtherPc: false, NtfySettings.NewTopic);

    private static JsonObject Parse(string json) => Assert.IsType<JsonObject>(JsonNode.Parse(json));
}
