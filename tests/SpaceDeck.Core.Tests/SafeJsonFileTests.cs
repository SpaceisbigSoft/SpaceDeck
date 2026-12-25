using System.Text.Json;
using SpaceDeck.Core.Alerts;
using SpaceDeck.Core.Automation;
using SpaceDeck.Core.Calculated;
using SpaceDeck.Core.Customization;
using SpaceDeck.Core.Dashboards;
using SpaceDeck.Core.Storage;

namespace SpaceDeck.Core.Tests;

public sealed class SafeJsonFileTests : IDisposable
{
    private static readonly TimeSpan ShortRetry = TimeSpan.FromMilliseconds(150);
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "spacedeck-safe-" + Guid.NewGuid().ToString("N"));
    private readonly string _path;

    public SafeJsonFileTests()
    {
        Directory.CreateDirectory(_dir);
        _path = Path.Combine(_dir, "settings.json");
    }

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private static List<int>? Parse(string json) => JsonSerializer.Deserialize<List<int>>(json);

    private SafeJsonFile Open() => new(_path, ShortRetry);

    private string[] Kept() => Directory.GetFiles(_dir, "*.unreadable-*");

    private FileStream Lock() => new(_path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);

    /// <summary>Written straight over the last copy, a full disk would leave half of it.</summary>
    [Fact]
    public void ACopyThatCantBeWritten_LeavesTheLastOneWhole()
    {
        var file = Open();
        Assert.True(file.Save("[1]"));
        Assert.True(file.Save("[2]"));
        Assert.Equal("[1]", File.ReadAllText(file.CopyPath));

        Directory.CreateDirectory(file.CopyPath + ".tmp"); // in the way of the new copy
        Assert.True(file.Save("[3]"));
        Assert.Equal(("[3]", "[1]"), (File.ReadAllText(_path), File.ReadAllText(file.CopyPath)));
        Directory.Delete(file.CopyPath + ".tmp");
        Assert.True(file.Save("[4]"));
        Assert.Equal("[3]", File.ReadAllText(file.CopyPath));
        Assert.Empty(Directory.GetFiles(_dir, "*.tmp"));
    }

    [Fact]
    public void NoFile_IsAFirstRun_AndCanBeSaved()
    {
        var file = Open();

        Assert.Null(file.Load(Parse));
        Assert.Equal(StoredFileState.Missing, file.State);
        Assert.Null(file.Problem("your settings"));
        Assert.True(file.Save("[1]"));
        Assert.Equal([1], Open().Load(Parse)!);
        Assert.False(File.Exists(_path + ".tmp"));
    }

    [Fact]
    public void Save_KeepsTheVersionBeforeIt()
    {
        var file = Open();
        file.Save("[1]");
        file.Save("[2]");

        Assert.Equal("[2]", File.ReadAllText(_path));
        Assert.Equal("[1]", File.ReadAllText(file.CopyPath));
    }

    [Theory]
    [InlineData("")]
    [InlineData("{ nope")]
    [InlineData("\0\0\0\0\0\0")] // what a power cut can leave
    [InlineData("null")]
    [InlineData("[\"a value only a newer version knows\"]")]
    public void DamagedFile_IsKept_AndTheLastGoodCopyIsUsed(string damaged)
    {
        File.WriteAllText(_path, damaged);
        File.WriteAllText(_path + ".bak", "[7]");
        var file = Open();

        Assert.Equal([7], file.Load(Parse)!);

        Assert.Equal(StoredFileState.Recovered, file.State);
        Assert.Equal(damaged, File.ReadAllText(Assert.Single(Kept())));
        Assert.Equal("[7]", File.ReadAllText(_path));
        Assert.Contains(Path.GetFileName(file.KeptAs!), file.Problem("your settings"), StringComparison.Ordinal);

        // Told once: the next start finds a good file.
        var next = Open();
        next.Load(Parse);
        Assert.Null(next.Problem("your settings"));
        Assert.Single(Kept());
    }

    [Fact]
    public void DamagedFile_WithoutACopy_IsKeptBeforeTheFirstSave()
    {
        File.WriteAllText(_path, "{ nope");
        var file = Open();

        Assert.Null(file.Load(Parse));
        Assert.Equal(StoredFileState.Damaged, file.State);
        Assert.True(file.Save("[1]"));

        Assert.Equal("{ nope", File.ReadAllText(Assert.Single(Kept())));
        Assert.Equal("[1]", File.ReadAllText(_path));
        Assert.False(File.Exists(file.CopyPath)); // the damaged file never becomes the good copy
    }

    [Fact]
    public void DamagedFileLeftInPlace_IsNeverWrittenOver()
    {
        File.WriteAllText(_path, "{ nope");
        var file = Open();

        Assert.Null(file.Load(Parse, keepDamaged: false));

        Assert.False(file.Save("[1]"));
        Assert.Equal("{ nope", File.ReadAllText(_path));
        Assert.Empty(Kept());
    }

    [Fact]
    public void MissingFile_ComesBackFromTheCopy()
    {
        File.WriteAllText(_path + ".bak", "[7]");
        var file = Open();

        Assert.Equal([7], file.Load(Parse)!);
        Assert.Equal(StoredFileState.Recovered, file.State);
        Assert.Equal("[7]", File.ReadAllText(_path));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("{ nope")]
    public void ALockedCopy_IsNotTakenForAFirstRun(string? damaged)
    {
        File.WriteAllText(_path + ".bak", "[7]");
        if (damaged is not null)
        {
            File.WriteAllText(_path, damaged);
        }

        var file = Open();
        using (new FileStream(_path + ".bak", FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            Assert.Null(file.Load(Parse));
        }

        Assert.Equal(StoredFileState.Locked, file.State);
        Assert.False(file.Save("[1]"));
        Assert.Equal([7], Open().Load(Parse)!); // the next start finds it
    }

    [Fact]
    public void AnUnreadableCopyWithoutTheFile_IsKept_AndIsNoFirstRun()
    {
        File.WriteAllText(_path + ".bak", "{ nope");
        var file = Open();

        Assert.Null(file.Load(Parse));
        Assert.Equal(StoredFileState.Damaged, file.State);
        file.Save("[1]");
        file.Save("[2]"); // this one writes over the copy
        Assert.Equal("{ nope", File.ReadAllText(Assert.Single(Kept())));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void LockedFile_IsNeverWrittenOver(bool hasCopy)
    {
        File.WriteAllText(_path, "[1,2,3]");
        if (hasCopy)
        {
            File.WriteAllText(_path + ".bak", "[1,2]");
        }

        var file = Open();
        using (Lock())
        {
            var loaded = file.Load(Parse);
            Assert.Equal(hasCopy ? new[] { 1, 2 } : null, loaded?.ToArray());
        }

        Assert.Equal(StoredFileState.Locked, file.State);
        Assert.False(file.CanSave);
        Assert.False(file.Save("[]")); // the lock is gone, but what is in memory isn't what the file holds
        Assert.Equal("[1,2,3]", File.ReadAllText(_path));
        Assert.Contains("won't be saved", file.Problem("your settings"), StringComparison.Ordinal);
        Assert.Equal([1, 2, 3], Open().Load(Parse)!);
    }

    [Fact]
    public async Task BrieflyLockedFile_IsTriedAgain()
    {
        File.WriteAllText(_path, "[1]");
        var held = Lock();
        var release = Task.Run(async () =>
        {
            await Task.Delay(300);
            await held.DisposeAsync();
        });
        var file = new SafeJsonFile(_path, TimeSpan.FromSeconds(20));

        Assert.Equal([1], file.Load(Parse)!);
        Assert.Equal(StoredFileState.Loaded, file.State);
        await release;
    }

    [Fact]
    public void FailedSave_IsToldOnce_UntilASaveWorks()
    {
        var notices = new StorageNotices();
        var blocked = Path.Combine(_dir, "blocked.json");
        Directory.CreateDirectory(blocked); // a folder in its place: the file can't be written
        var file = new SafeJsonFile(blocked, ShortRetry);

        notices.Save(file, "[1]");
        Assert.Contains("blocked.json", notices.Current, StringComparison.Ordinal);
        Assert.False(File.Exists(blocked + ".tmp"));
        notices.Dismiss();
        notices.Save(file, "[2]");
        Assert.Null(notices.Current);

        Directory.Delete(blocked);
        notices.Save(file, "[3]");
        Assert.Equal("[3]", File.ReadAllText(blocked));
        Assert.Null(notices.Current);

        notices.Report("save blocked.json", "again");
        Assert.Equal("again", notices.Current);
        notices.Save(file, "[4]");
        Assert.Null(notices.Current);
    }

    [Fact]
    public void AFailedSave_LeavesTheLastGoodCopy()
    {
        File.WriteAllText(_path, "[2]");
        File.WriteAllText(_path + ".bak", "[1]");
        var file = Open();
        file.Load(Parse);
        Directory.CreateDirectory(_path + ".tmp"); // the new file can't be written, as on a full disk
        Assert.ThrowsAny<Exception>(() => file.Save("[3]"));
        Assert.Equal(("[2]", "[1]"), (File.ReadAllText(_path), File.ReadAllText(_path + ".bak")));

        Directory.Delete(_path + ".tmp");
        file.Save("[3]");
        Assert.Equal(("[3]", "[2]"), (File.ReadAllText(_path), File.ReadAllText(_path + ".bak")));
    }

    [Fact]
    public void AFileDamagedWhileTheAppRuns_DoesNotBecomeTheCopy()
    {
        File.WriteAllText(_path, "[1]");
        var file = Open();
        file.Load(Parse);
        file.Save("[2]");
        File.WriteAllText(_path, "\0\0\0");
        file.Save("[3]");
        Assert.Equal(("[3]", "[1]"), (File.ReadAllText(_path), File.ReadAllText(_path + ".bak")));
        Assert.Equal("\0\0\0", File.ReadAllText(Assert.Single(Kept())));
    }

    [Fact]
    public void Notices_AreShownOneAfterTheOther()
    {
        var notices = new StorageNotices();
        var changes = 0;
        notices.Changed += () => changes++;
        notices.Report("a", "first");
        notices.Report("a", "first again");
        notices.Report("b", "second");

        Assert.Equal("first", notices.Current);
        notices.Dismiss();
        Assert.Equal("second", notices.Current);
        notices.Dismiss();
        Assert.Null(notices.Current);
        Assert.Equal(4, changes);
        Assert.Null(AppNotices.ForStorage(null));
        Assert.Equal("OK", AppNotices.ForStorage("text")?.ActionText);
    }

    [Fact]
    public void SensorNames_SurviveALockedStart()
    {
        var path = Path.Combine(_dir, "sensors.json");
        var saved = new SensorCustomizations();
        saved.Overrides["/fan/1"] = new SensorOverride { Name = "Front" };
        CustomizationStore.Save(path, saved);

        var file = new SafeJsonFile(path, ShortRetry);
        SensorCustomizations loaded;
        using (new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            loaded = CustomizationStore.Load(file);
        }

        loaded.Known["/fan/1"] = new KnownSensor { Name = "Fan #1" }; // the first catalog is recorded and saved
        Assert.False(file.Save(CustomizationStore.Serialize(loaded)));
        Assert.Equal("Front", CustomizationStore.Load(path).Overrides["/fan/1"].Name);
    }

    [Fact]
    public void UnknownKeys_AreWrittenBack()
    {
        var customizations = CustomizationStore.Parse("""{ "overrides": { "/a": { "name": "A", "newKey": 1 }, "/b": { "newKey": 2 } }, "newList": [ { "x": null } ] }""")!;
        var again = CustomizationStore.Serialize(CustomizationStore.Parse(CustomizationStore.Serialize(customizations))!);
        Assert.Contains("newList", again, StringComparison.Ordinal);
        Assert.Equal(1, customizations.Overrides["/a"].Clone().OtherKeys!["newKey"].GetInt32());
        Assert.Equal(2, CustomizationStore.Parse(again)!.Overrides["/b"].OtherKeys!["newKey"].GetInt32());

        var doc = DashboardRepository.Deserialize("""{ "name": "Main", "glow": 3, "tiles": [ { "type": "Clock", "shape": "round" } ] }""")!;
        var copy = DashboardRepository.Deserialize(DashboardRepository.Serialize(doc.Clone("Copy")))!;
        Assert.Equal(3, copy.OtherKeys!["glow"].GetInt32());
        Assert.Equal("round", Assert.Single(copy.Tiles).OtherKeys!["shape"].GetString());
    }

    [Fact]
    public void NumbersTooBigForTheirType_AreWrittenAsNotSet()
    {
        var options = new JsonSerializerOptions();
        FiniteNumbers.AddTo(options);
        var numbers = JsonSerializer.Deserialize<Numbers>("""{ "A": 1e999, "B": 1e999, "C": 1e99, "D": null, "E": 1.5 }""", options)!;
        Assert.Null(numbers.B); // the same before and after a restart
        Assert.Equal("""{"A":0,"B":null,"C":0,"D":null,"E":1.5}""", JsonSerializer.Serialize(numbers, options));
    }

    private sealed record Numbers(double A, double? B, float C, double? D, float E);

    [Fact]
    public void ComputedValuesInAFile_AreNotUnknownKeys()
    {
        // Read-only properties are written too; taken for unknown keys, they would end up in the file twice.
        Assert.Null(Again(new AlertRule { SensorId = "/a", WarningAbove = 1 }).OtherKeys);
        Assert.Null(Again(new AutomationRule()).OtherKeys);
        Assert.Null(Again(new CalculatedSensor()).OtherKeys);

        static T Again<T>(T value) => JsonSerializer.Deserialize<T>(JsonSerializer.Serialize(value))!;
    }

    [Fact]
    public void DamagedDashboards_AreReported_RecoveredOrLeftAlone()
    {
        var repo = new DashboardRepository(_dir);
        var doc = new DashboardDocument { Id = "main", Name = "Before" };
        repo.Save(doc);
        doc.Name = "After";
        repo.Save(doc);
        File.WriteAllText(Path.Combine(_dir, "main.json"), "");
        File.WriteAllText(Path.Combine(_dir, "broken.json"), "{ nope");

        repo = new DashboardRepository(_dir);
        Assert.Equal("Before", Assert.Single(repo.LoadAll()).Name);
        Assert.NotNull(repo.LoadProblem);
        Assert.Equal("{ nope", File.ReadAllText(Path.Combine(_dir, "broken.json")));
        Assert.Single(Kept()); // the empty main.json; the other one is still where it was

        repo.Delete("main");
        File.Delete(Path.Combine(_dir, "broken.json"));
        Assert.Empty(repo.LoadAll());
        Assert.Null(repo.LoadProblem);
        Assert.Empty(Directory.GetFiles(_dir, "*.bak"));
    }

    [Fact]
    public void LockedDashboard_IsShownFromItsCopy_ButNotSaved()
    {
        var repo = new DashboardRepository(_dir);
        var doc = new DashboardDocument { Id = "main", Name = "Before" };
        repo.Save(doc);
        doc.Name = "After";
        repo.Save(doc);
        var path = Path.Combine(_dir, "main.json");

        repo = new DashboardRepository(_dir);
        DashboardDocument loaded;
        using (new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            loaded = Assert.Single(repo.LoadAll());
        }

        Assert.Equal("Before", loaded.Name);
        Assert.NotNull(repo.LoadProblem);
        Assert.Throws<IOException>(() => repo.Save(loaded));
        Assert.Equal("After", Assert.Single(new DashboardRepository(_dir).LoadAll()).Name);
    }
}
