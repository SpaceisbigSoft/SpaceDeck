using System.Text;
using SpaceDeck.Core.Updates;
using Xunit;

namespace SpaceDeck.Core.Tests;

public class UpdateFeedTests
{
    private const string Hash = "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef";

    private static ReleaseInfo? Parse(string json) => ReleaseFeed.Parse(Encoding.UTF8.GetBytes(json));

    private static string Release(string assets, string tag = "v0.2.0", bool prerelease = false) => $$"""
        {
          "tag_name": "{{tag}}", "name": "SpaceDeck 0.2.0", "body": "Notes",
          "html_url": "https://github.com/SpaceisbigSoft/SpaceDeck/releases/tag/{{tag}}",
          "draft": false, "prerelease": {{(prerelease ? "true" : "false")}},
          "assets": [ {{assets}} ]
        }
        """;

    private const string MsiAsset = """
        { "name": "SpaceDeck-0.2.0-x64.msi", "size": 93000000,
          "browser_download_url": "https://github.com/SpaceisbigSoft/SpaceDeck/releases/download/v0.2.0/SpaceDeck-0.2.0-x64.msi" }
        """;

    private const string SumsAsset = """
        { "name": "SHA256SUMS.txt", "size": 90,
          "browser_download_url": "https://github.com/SpaceisbigSoft/SpaceDeck/releases/download/v0.2.0/SHA256SUMS.txt" }
        """;

    [Fact]
    public void Release_with_installer_and_checksums_can_be_installed()
    {
        var release = Parse(Release(MsiAsset + "," + SumsAsset));

        Assert.NotNull(release);
        Assert.Equal(new Version(0, 2, 0), release.Version);
        Assert.True(release.CanInstall);
        Assert.Equal("SpaceDeck-0.2.0-x64.msi", release.Installer!.Name);
        Assert.Equal(93000000, release.Installer.Size);
        Assert.Equal("SHA256SUMS.txt", release.Checksums!.Name);
    }

    [Fact]
    public void Release_without_checksums_cannot_be_installed()
    {
        var release = Parse(Release(MsiAsset));
        Assert.NotNull(release);
        Assert.False(release.CanInstall);
    }

    [Fact]
    public void An_installer_of_another_version_is_not_the_releases()
    {
        var release = Parse(Release(MsiAsset.Replace("0.2.0", "0.1.0", StringComparison.Ordinal).Replace("v0.1.0", "v0.2.0", StringComparison.Ordinal) + "," + SumsAsset));
        Assert.NotNull(release);
        Assert.Equal(["SpaceDeck-0.1.0-x64.msi", "SHA256SUMS.txt"], release.Assets.Select(a => a.Name));
        Assert.False(release.CanInstall);
    }

    [Fact]
    public void A_test_versions_installer_left_in_the_release_is_passed_over()
    {
        var release = Parse(Release(MsiAsset.Replace("SpaceDeck-0.2.0-x64", "SpaceDeck-0.2.0-beta.1-x64", StringComparison.Ordinal) + "," + MsiAsset + "," + SumsAsset));
        Assert.Equal("SpaceDeck-0.2.0-x64.msi", release!.Installer!.Name);
    }

    [Theory]
    [InlineData("\"many\"")]
    [InlineData("null")]
    [InlineData("1.5")]
    public void An_unusable_size_costs_only_the_size(string size)
    {
        var release = Parse(Release(MsiAsset.Replace("93000000", size, StringComparison.Ordinal) + "," + SumsAsset));
        Assert.NotNull(release);
        Assert.True(release.CanInstall);
        Assert.Equal(0, release.Installer!.Size);
    }

    [Fact]
    public void Prereleases_and_drafts_are_ignored()
    {
        Assert.Null(Parse(Release(MsiAsset, "v0.3.0-beta.1", prerelease: true)));
        Assert.Null(Parse("""{ "tag_name": "v1.0.0", "draft": true }"""));
    }

    [Theory]
    [InlineData("http://github.com/x/SpaceDeck-0.2.0-x64.msi")]                  // not https
    [InlineData("https://evil.example.com/SpaceDeck-0.2.0-x64.msi")]           // other host
    [InlineData("https://github.com.evil.example/SpaceDeck-0.2.0-x64.msi")]    // look-alike host
    [InlineData("https://github.com:8443/SpaceDeck-0.2.0-x64.msi")]            // other port
    [InlineData("https://user@github.com/SpaceDeck-0.2.0-x64.msi")]            // credentials in the address
    public void Assets_from_other_addresses_are_dropped(string address)
    {
        var asset = $$"""{ "name": "SpaceDeck-0.2.0-x64.msi", "size": 1, "browser_download_url": "{{address}}" }""";
        var release = Parse(Release(asset + "," + SumsAsset));
        Assert.NotNull(release);
        Assert.Null(release.Installer);
        Assert.False(release.CanInstall);
    }

    [Theory]
    [InlineData("https://github.com/someone/SpaceDeck/releases/download/v0.2.0/SpaceDeck-0.2.0-x64.msi")]          // another owner
    [InlineData("https://github.com/SpaceisbigSoft/SpaceDeck-fork/releases/download/v0.2.0/SpaceDeck-0.2.0-x64.msi")] // another repository
    [InlineData("https://github.com/SpaceisbigSoft/SpaceDeck/releases/download/v0.1.0/SpaceDeck-0.2.0-x64.msi")]    // another release's tag
    [InlineData("https://github.com/SpaceisbigSoft/SpaceDeck/releases/download/v0.2.0/Other.msi")]                  // another file's link
    [InlineData("https://github.com/SpaceisbigSoft/SpaceDeck/releases/download/v0.2.0/SpaceDeck-0.2.0-x64.msi?x=1")] // a query
    [InlineData("https://github.com/SpaceisbigSoft/SpaceDeck/releases/download/v0.2.0/../../../../x/y/releases/download/v0.2.0/SpaceDeck-0.2.0-x64.msi")]
    [InlineData("https://objects.githubusercontent.com/SpaceisbigSoft/SpaceDeck/releases/download/v0.2.0/SpaceDeck-0.2.0-x64.msi")] // not the link GitHub gives
    public void Assets_outside_this_release_of_SpaceDecks_repository_are_dropped(string address)
    {
        var asset = $$"""{ "name": "SpaceDeck-0.2.0-x64.msi", "size": 1, "browser_download_url": "{{address}}" }""";
        var release = Parse(Release(asset + "," + SumsAsset));
        Assert.NotNull(release);
        Assert.Null(release.Installer);
        Assert.False(release.CanInstall);
    }

    [Fact]
    public void Release_file_addresses_compare_the_owner_without_case_and_the_tag_and_name_exactly()
    {
        const string Name = "SpaceDeck-0.2.0-x64.msi";
        Assert.True(UpdateDownloadPolicy.IsReleaseFileAddress(
            new Uri($"https://github.com/spaceisbigsoft/spacedeck/releases/download/v0.2.0/{Name}"), "v0.2.0", Name));
        Assert.False(UpdateDownloadPolicy.IsReleaseFileAddress(
            new Uri($"https://github.com/SpaceisbigSoft/SpaceDeck/releases/download/V0.2.0/{Name}"), "v0.2.0", Name));
        Assert.False(UpdateDownloadPolicy.IsReleaseFileAddress(
            new Uri($"https://github.com/SpaceisbigSoft/SpaceDeck/releases/download/v0.2.0/{Name}#x"), "v0.2.0", Name));
    }

    /// <summary>One thing wrong at a time in the right link, in either file: the checksums decide what the installer may be.</summary>
    [Theory]
    [InlineData("https://", "http://")]
    [InlineData("github.com", "github.com.evil.example")]
    [InlineData("github.com", "evil.example")]
    [InlineData("github.com", "github.com:8443")]
    [InlineData("github.com", "user@github.com")]
    [InlineData("github.com", "github.com@evil.example")]
    [InlineData("github.com", "g\u0456thub.com")] // a Cyrillic i
    public void AnAddressWithOneThingWrong_IsNotDownloadedFrom(string right, string wrong)
    {
        foreach (var broken in new[] { MsiAsset, SumsAsset })
        {
            var asset = broken.Replace(right, wrong, StringComparison.Ordinal);
            Assert.NotEqual(broken, asset);
            var release = Parse(Release(broken == MsiAsset ? asset + "," + SumsAsset : MsiAsset + "," + asset));
            Assert.NotNull(release);
            Assert.False(release.CanInstall);
            Assert.Single(release.Assets);
        }

        // The same for where a download is redirected to.
        const string Target = "https://github.com/a/b";
        Assert.True(UpdateDownloadPolicy.IsAllowedAddress(new Uri(Target)));
        Assert.False(UpdateDownloadPolicy.IsAllowedAddress(new Uri(Target.Replace(right, wrong, StringComparison.Ordinal))));
    }

    [Fact]
    public void Checksum_file_takes_no_other_files_line_for_the_installers()
    {
        const string Name = "SpaceDeck-0.2.0-x64.msi";
        var other = new string('f', 64);
        Assert.Equal(Hash, Sha256Sums.Find($"{other}  {Name}.bak\n{other}  old/{Name}\n{other}  x{Name}\n{Hash}  {Name}\n", Name));
        Assert.Null(Sha256Sums.Find($"{other}  {Name}.bak\n{other}  old/{Name}\n", Name));
        Assert.Null(Sha256Sums.Find($"{new string('g', 64)}  {Name}", Name)); // no hex
        Assert.Null(Sha256Sums.Find($"{Hash}0  {Name}", Name)); // too long
        Assert.Null(Sha256Sums.Find("", Name));
    }

    [Theory]
    [InlineData("https://github.com/SpaceisbigSoft/SpaceDeck/releases/tag/v0.2.0", true)]
    [InlineData("https://github.com/someone/SpaceDeck/releases/tag/v0.2.0", false)]
    [InlineData("https://github.com/SpaceisbigSoft/SpaceDeck-fork/releases/tag/v0.2.0", false)]
    [InlineData("https://evil.example/SpaceisbigSoft/SpaceDeck/releases/tag/v0.2.0", false)]
    [InlineData("http://github.com/SpaceisbigSoft/SpaceDeck/releases/tag/v0.2.0", false)]
    public void Only_SpaceDecks_own_release_page_is_linked(string page, bool kept)
    {
        var json = Release(MsiAsset + "," + SumsAsset).Replace(
            "https://github.com/SpaceisbigSoft/SpaceDeck/releases/tag/v0.2.0", page, StringComparison.Ordinal);
        var release = Parse(json);
        Assert.NotNull(release);
        Assert.Equal(kept ? page : "", release.Url);
    }

    [Theory]
    [InlineData("SpaceDeck-0.2.0-x64.msi", true)]
    [InlineData("SpaceDeck-0.2.0-beta.1-x64.msi", true)]
    [InlineData("..\\SpaceDeck-0.2.0-x64.msi", false)]
    [InlineData("SpaceDeck-0.2.0-x64.msi.exe", false)]
    [InlineData("Other-0.2.0-x64.msi", false)]
    [InlineData("SpaceDeck-0.2/0-x64.msi", false)]
    public void Installer_names_are_plain_file_names(string name, bool expected) =>
        Assert.Equal(expected, UpdateDownloadPolicy.IsInstallerName(name));

    [Theory]
    [InlineData("https://objects.githubusercontent.com/a/b", true)]
    [InlineData("https://release-assets.githubusercontent.com/a/b", true)]
    [InlineData("https://GitHub.com/a/b", true)]
    [InlineData("https://raw.githubusercontent.com/a/b", false)]
    public void Redirect_targets_are_checked(string address, bool expected) =>
        Assert.Equal(expected, UpdateDownloadPolicy.IsAllowedAddress(new Uri(address)));

    [Fact]
    public void Checksum_file_finds_the_installer_line()
    {
        var text = $"ffff  other.zip\r\n{Hash.ToUpperInvariant()}  SpaceDeck-0.2.0-x64.msi\r\n";
        Assert.Equal(Hash, Sha256Sums.Find(text, "SpaceDeck-0.2.0-x64.msi"));
        Assert.Equal(Hash, Sha256Sums.Find($"{Hash} *SpaceDeck-0.2.0-x64.msi", "SpaceDeck-0.2.0-x64.msi"));
        Assert.Null(Sha256Sums.Find(text, "SpaceDeck-0.3.0-x64.msi"));
        Assert.Null(Sha256Sums.Find("abc  SpaceDeck-0.2.0-x64.msi", "SpaceDeck-0.2.0-x64.msi")); // not a SHA-256
    }

    [Theory]
    [InlineData("v1.2.3", 1, 2, 3)]
    [InlineData("1.2", 1, 2, 0)]
    [InlineData("v0.2.0-beta.1", 0, 2, 0)]
    public void Versions_are_read_from_tags(string tag, int major, int minor, int build) =>
        Assert.Equal(new Version(major, minor, build), ReleaseFeed.ParseVersion(tag));
}
