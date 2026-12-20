using System.Net;
using System.Net.Http;
using SpaceDeck.App.Services;
using SpaceDeck.Core.Updates;

namespace SpaceDeck.App.Tests;

/// <summary>The app's side of updating; the feed and address rules themselves are tested in Core (UpdateFeedTests).</summary>
public class UpdateServiceTests
{
    private const string Download = "https://github.com/SpaceisbigSoft/SpaceDeck/releases/download/v99.0.0/";

    private static readonly ReleaseAsset Installer = new("SpaceDeck-99.0.0-x64.msi", new Uri(Download + "SpaceDeck-99.0.0-x64.msi"), 1000);
    private static readonly ReleaseAsset Checksums = new("SHA256SUMS.txt", new Uri(Download + "SHA256SUMS.txt"), 100);

    /// <summary>No tray icon: nothing here gets as far as a notification.</summary>
    private static UpdateService Create(string? feed = null) => new(new AppSettings { UpdateFeedUrl = feed }, null!);

    [Fact]
    public void ThisVersion_IsNotNewerThanItself()
    {
        var current = UpdateService.CurrentVersion;
        Assert.True(current > new Version(0, 2, 0)); // the real version, not a missing one read as 0.0.0
        Assert.Equal(-1, current.Revision); // three parts like a release's: 0.2.2.0 would count as newer than 0.2.2
        Assert.Equal(current, ReleaseFeed.ParseVersion($"v{current}"));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void WithoutAnOverride_TheBuiltInFeedIsUsed(string? feed) =>
        Assert.Equal(UpdateService.DefaultFeedUrl, Create(feed).FeedUrl);

    [Theory]
    [InlineData("http://api.github.com/repos/SpaceisbigSoft/SpaceDeck/releases/latest")]
    [InlineData("file:///C:/feed.json")]
    [InlineData("not an address")]
    public async Task AFeedWithoutHttps_IsNeverAsked(string feed)
    {
        var updates = Create(feed);
        await updates.CheckAsync();
        Assert.Equal("The update feed must be an https:// address.", updates.Status);
        Assert.Null(updates.Available);
    }

    [Fact]
    public void Install_IsOfferedOnlyWithInstallerAndChecksums()
    {
        var updates = Create();
        Assert.False(updates.CanInstall);

        updates.Available = Release(Installer);
        Assert.False(updates.CanInstall);

        updates.Available = Release(Installer, Checksums);
        Assert.True(updates.CanInstall);

        updates.IsInstalling = true; // one at a time
        Assert.False(updates.CanInstall);
    }

    [Theory]
    [InlineData("https://release-assets.githubusercontent.com/x/y")]
    [InlineData("https://github.com/SpaceisbigSoft/SpaceDeck/releases/download/v99.0.0/SHA256SUMS.txt")]
    public void ADownload_FromGitHub_IsAccepted(string address)
    {
        using var response = Answer(HttpStatusCode.OK, address);
        UpdateService.EnsureAllowedResponse(response);
    }

    [Theory]
    [InlineData("https://evil.example/SpaceDeck-99.0.0-x64.msi")] // where a redirect ended up
    [InlineData("http://github.com/SpaceisbigSoft/SpaceDeck/releases/download/v99.0.0/SHA256SUMS.txt")]
    [InlineData(null)]
    public void ADownload_FromAnywhereElse_IsRefused(string? address)
    {
        using var response = Answer(HttpStatusCode.OK, address);
        Assert.Throws<InvalidOperationException>(() => UpdateService.EnsureAllowedResponse(response));
    }

    [Fact]
    public void AFailedDownload_IsRefused()
    {
        using var response = Answer(HttpStatusCode.NotFound, Checksums.Url.AbsoluteUri);
        Assert.Throws<HttpRequestException>(() => UpdateService.EnsureAllowedResponse(response));
    }

    private static ReleaseInfo Release(params ReleaseAsset[] assets) => new(new Version(99, 0, 0), "v99.0.0", "SpaceDeck 99", "", "", assets);

    private static HttpResponseMessage Answer(HttpStatusCode status, string? address) => new(status)
    {
        RequestMessage = address is null ? null : new HttpRequestMessage(HttpMethod.Get, address),
    };
}
