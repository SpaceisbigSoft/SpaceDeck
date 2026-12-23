using SpaceDeck.Core.Dashboards;

namespace SpaceDeck.Core.Tests;

public sealed class LayoutCopyTests : IDisposable
{
    private static readonly Version V030 = new(0, 3, 0, 0);

    private readonly string _dir = Path.Combine(Path.GetTempPath(), "spacedeck-copy-" + Guid.NewGuid().ToString("N"));

    public LayoutCopyTests() => Directory.CreateDirectory(Path.Combine(_dir, "dashboards"));

    private string Copy030 => Path.Combine(_dir, "layout copy before 0.3.0");

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    [Fact]
    public void FirstStart_CopiesDashboardsAndSettings_OnceAndNeverAgain()
    {
        WriteLayout("Old");
        Assert.Null(Start(V030));

        Assert.Equal(Copy030, LayoutCopy.Find(_dir));
        Assert.Equal("0.3.0", LayoutCopy.VersionOf(Copy030));
        Assert.Equal("safe SETTINGS", File.ReadAllText(Path.Combine(Copy030, "settings.json")));
        Assert.Equal("Old", Assert.Single(LayoutCopy.ReadDashboards(Copy030).Dashboards).Name);

        // Later starts, also of 0.3.1, and one whose marker is gone: the copy stays.
        WriteLayout("New");
        Assert.Null(Start(V030));
        Assert.Null(Start(new Version(0, 3, 1)));
        File.Delete(Path.Combine(_dir, LayoutCopy.MarkerFile));
        Assert.Null(Start(V030));
        Assert.Equal("Old", Assert.Single(LayoutCopy.ReadDashboards(Copy030).Dashboards).Name);

        // The next minor version makes its own, which is then the one to restore.
        Assert.Null(Start(new Version(0, 10, 2)));
        Assert.EndsWith("layout copy before 0.10.0", LayoutCopy.Find(_dir), StringComparison.Ordinal);
        Assert.True(Directory.Exists(Copy030));
    }

    [Fact]
    public void ANewInstall_HasNothingToCopy_NowOrAtItsSecondStart()
    {
        Assert.Null(Start(V030));
        WriteLayout("First");
        Assert.Null(Start(V030));
        Assert.Null(LayoutCopy.Find(_dir));
    }

    [Fact]
    public void AnEarlierVersion_MakesNoCopy()
    {
        WriteLayout("Old");
        Assert.Null(Start(new Version(0, 2, 3)));
        Assert.Null(LayoutCopy.Find(_dir));
        Assert.False(File.Exists(Path.Combine(_dir, LayoutCopy.MarkerFile)));
    }

    [Fact]
    public void AFailedCopy_LeavesNothingBehind_IsReported_AndTriedAgain()
    {
        WriteLayout("Old");
        var problem = LayoutCopy.BeforeFirstStart(_dir, V030, _ => throw new IOException("The disk is full."));

        Assert.Contains("The disk is full.", problem, StringComparison.Ordinal);
        Assert.Null(LayoutCopy.Find(_dir));
        Assert.Empty(Directory.GetDirectories(_dir, "layout copy*"));
        Assert.Null(Start(V030));
        Assert.NotNull(LayoutCopy.Find(_dir));
    }

    [Fact]
    public void DamagedSettings_StayOutOfTheCopy()
    {
        WriteLayout("Old");
        Assert.Null(LayoutCopy.BeforeFirstStart(_dir, V030, _ => throw new System.Text.Json.JsonException()));
        Assert.False(File.Exists(Path.Combine(Copy030, "settings.json")));
        Assert.Single(LayoutCopy.ReadDashboards(Copy030).Dashboards);
    }

    [Fact]
    public void ReadingTheCopy_LeavesItAsItIs_AndCountsWhatItCantRead()
    {
        WriteLayout("Old");
        File.WriteAllText(Path.Combine(_dir, "dashboards", "broken.json"), "{ nope");
        File.WriteAllText(Path.Combine(_dir, "dashboards", "Main copy.json"), """{ "name": "By hand", "order": 5 }""");
        Assert.Null(Start(V030));
        var files = Directory.GetFiles(Copy030, "*", SearchOption.AllDirectories);

        var (dashboards, unreadable) = LayoutCopy.ReadDashboards(Copy030);
        Assert.Equal(["Old", "By hand"], dashboards.Select(d => d.Name));
        Assert.Equal("main", dashboards[0].Id);
        Assert.Equal(1, unreadable);
        Assert.Equal(files, Directory.GetFiles(Copy030, "*", SearchOption.AllDirectories));
    }

    private string? Start(Version version) => LayoutCopy.BeforeFirstStart(_dir, version, text => "safe " + text);

    private void WriteLayout(string name)
    {
        File.WriteAllText(Path.Combine(_dir, "settings.json"), "SETTINGS");
        File.WriteAllText(Path.Combine(_dir, "dashboards", "main.json"), DashboardRepository.Serialize(new DashboardDocument { Name = name }));
    }
}
