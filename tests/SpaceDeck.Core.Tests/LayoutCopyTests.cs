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
    public void AFailedCopy_IsNotOffered_IsReported_AndTriedAgain()
    {
        WriteLayout("Old");
        var problem = LayoutCopy.BeforeFirstStart(_dir, V030, _ => throw new IOException("The disk is full."));

        Assert.Contains("The disk is full.", problem, StringComparison.Ordinal);
        Assert.Null(LayoutCopy.Find(_dir));
        Assert.Null(Start(V030));
        Assert.Equal(Copy030, Assert.Single(Directory.GetDirectories(_dir, "layout copy*")));
        Assert.Equal("safe SETTINGS", File.ReadAllText(Path.Combine(Copy030, "settings.json")));
    }

    [Fact]
    public async Task AFileLockedForAMoment_IsWaitedFor()
    {
        WriteLayout("Old");
        var held = Lock("main.json");
        var release = Task.Run(async () =>
        {
            await Task.Delay(400);
            held.Dispose();
        });
        Assert.Null(Start(V030));
        await release;
        Assert.Single(LayoutCopy.ReadDashboards(Copy030).Dashboards);
    }

    [Fact]
    public void ALockedFile_IsAddedAtTheNextStart_AndTheOthersStayAsTheyWere()
    {
        WriteLayout("Old");
        File.WriteAllText(Path.Combine(_dir, "dashboards", "held.json"), DashboardRepository.Serialize(new DashboardDocument { Name = "Held", Order = 1 }));
        using (Lock("held.json"))
        {
            Assert.Contains("try again at the next start", Start(V030), StringComparison.Ordinal);
        }

        Assert.Null(LayoutCopy.Find(_dir));
        WriteLayout("Changed under 0.3");
        Assert.Null(Start(V030));
        Assert.Equal(["Old", "Held"], LayoutCopy.ReadDashboards(Copy030).Dashboards.Select(d => d.Name));
    }

    [Fact]
    public void AFileChangedBeforeItCouldBeCopied_IsLeftOut_AndNamed()
    {
        WriteLayout("Old");
        var held = Path.Combine(_dir, "dashboards", "held.json");
        File.WriteAllText(held, DashboardRepository.Serialize(new DashboardDocument { Name = "Held" }));
        using (Lock("held.json"))
        {
            Assert.NotNull(Start(V030));
        }

        File.WriteAllText(held, DashboardRepository.Serialize(new DashboardDocument { Name = "Changed under 0.3" }));
        Assert.Contains("without held.json", Start(V030), StringComparison.Ordinal);
        Assert.Equal("Old", Assert.Single(LayoutCopy.ReadDashboards(Copy030).Dashboards).Name);
        Assert.Null(Start(V030)); // said once
    }

    /// <summary>Not even the copy's folder could be made at the first start, so its age can't say when that was.</summary>
    [Fact]
    public void WhatChangedSinceAFirstStartWithoutAFolder_IsNeverCalledTheOldLayout()
    {
        WriteLayout("Old");
        File.WriteAllText(Path.Combine(_dir, "dashboards", "other.json"), DashboardRepository.Serialize(new DashboardDocument { Name = "Other" }));
        File.WriteAllText(Copy030 + ".partial", ""); // in the folder's way
        Assert.Contains("try again at the next start", Start(V030), StringComparison.Ordinal);
        Assert.Contains("try again at the next start", Start(V030), StringComparison.Ordinal);

        File.Delete(Copy030 + ".partial");
        WriteLayout("Changed under 0.3");
        Assert.Contains("without settings.json, main.json", Start(V030), StringComparison.Ordinal);
        Assert.Equal("Other", Assert.Single(LayoutCopy.ReadDashboards(Copy030).Dashboards).Name);
        Assert.False(File.Exists(Path.Combine(_dir, LayoutCopy.FirstTryFile)));
        Assert.Null(Start(V030));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)] // nor could the time be noted: the settings, saved by 0.3, tell
    public void WithoutAnythingOld_ThereIsNoCopy_AndItIsSaid(bool isNoted)
    {
        WriteLayout("Old");
        File.WriteAllText(Copy030 + ".partial", "");
        Assert.NotNull(Start(V030));
        File.Delete(Copy030 + ".partial");
        if (!isNoted)
        {
            File.Delete(Path.Combine(_dir, LayoutCopy.FirstTryFile));
        }

        WriteLayout("Changed under 0.3");
        File.WriteAllText(Path.Combine(_dir, "settings.json"), """{ "Skin": "Nord", "NewLook": false }""");
        Assert.StartsWith("There is no copy of your layout from before 0.3.0", Start(V030), StringComparison.Ordinal);
        Assert.Empty(Directory.GetDirectories(_dir, "layout copy*"));
        Assert.Null(Start(V030)); // said once
    }

    /// <summary>The time of the first try is kept until it is noted that this version has started.</summary>
    [Fact]
    public void WithoutAMarker_ChangedFilesAreStillNotCalledOld()
    {
        WriteLayout("Old");
        File.WriteAllText(Copy030 + ".partial", "");
        Assert.NotNull(Start(V030));
        File.Delete(Copy030 + ".partial");
        Thread.Sleep(30); // file times are only so fine
        WriteLayout("Changed under 0.3");
        var marker = Path.Combine(_dir, LayoutCopy.MarkerFile);
        Directory.CreateDirectory(marker); // in the way
        Assert.StartsWith("There is no copy", Start(V030), StringComparison.Ordinal);
        Assert.StartsWith("There is no copy", Start(V030), StringComparison.Ordinal);
        Assert.Null(LayoutCopy.Find(_dir));

        Directory.Delete(marker);
        Assert.StartsWith("There is no copy", Start(V030), StringComparison.Ordinal);
        Assert.Null(Start(V030));
        Assert.Empty(Directory.GetDirectories(_dir, "layout copy*"));
    }

    [Fact]
    public void BeforeARestore_TodaysLayoutIsKept_WholeOrNotAtAll()
    {
        WriteLayout("Saved");
        File.WriteAllText(Path.Combine(_dir, "dashboards", "broken.json"), "{ nope");
        var now = new DateTime(2026, 12, 23, 4, 5, 6);
        var today = new Dictionary<string, string> { ["main"] = DashboardRepository.Serialize(new DashboardDocument { Name = "Not saved yet" }) };

        var kept = LayoutCopy.KeepBeforeRestore(_dir, today, "SAFE", now);
        Assert.Equal(Path.Combine(_dir, "before-restore", "2026-12-23 040506"), kept);
        Assert.Equal("SAFE", File.ReadAllText(Path.Combine(kept, "settings.json")));
        Assert.Equal("{ nope", File.ReadAllText(Path.Combine(kept, "dashboards", "broken.json")));
        Assert.Equal(today["main"], File.ReadAllText(Path.Combine(kept, "dashboards", "main.json")));
        Assert.EndsWith("040506-2", LayoutCopy.KeepBeforeRestore(_dir, today, "SAFE", now), StringComparison.Ordinal); // never over another

        using (Lock("broken.json"))
        {
            Assert.Throws<IOException>(() => LayoutCopy.KeepBeforeRestore(_dir, today, "SAFE", now.AddHours(1)));
        }

        Assert.Equal(2, Directory.GetDirectories(Path.Combine(_dir, "before-restore")).Length);
    }

    private FileStream Lock(string dashboard) => new(Path.Combine(_dir, "dashboards", dashboard), FileMode.Open, FileAccess.ReadWrite, FileShare.None);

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
        var files = Contents();

        var (dashboards, unreadable) = LayoutCopy.ReadDashboards(Copy030);
        Assert.Equal(["Old", "By hand"], dashboards.Select(d => d.Name));
        Assert.Equal("main", dashboards[0].Id);
        Assert.Equal(1, unreadable);
        Assert.Equal(files, Contents());

        string[] Contents() => [.. Directory.GetFiles(Copy030, "*", SearchOption.AllDirectories).Order(StringComparer.Ordinal)
            .Select(f => f + " " + Convert.ToHexString(File.ReadAllBytes(f)))];
    }

    private string? Start(Version version) => LayoutCopy.BeforeFirstStart(_dir, version, text => "safe " + text);

    private void WriteLayout(string name)
    {
        File.WriteAllText(Path.Combine(_dir, "settings.json"), "SETTINGS");
        File.WriteAllText(Path.Combine(_dir, "dashboards", "main.json"), DashboardRepository.Serialize(new DashboardDocument { Name = name }));
    }
}
