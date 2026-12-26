using SpaceDeck.Core.Replay;

namespace SpaceDeck.Core.Tests;

public sealed class RecordingFilesTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("spacedeck-recordings-").FullName;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    [Fact]
    public void ASecondRecordingWithTheSameName_GetsFilesOfItsOwn()
    {
        var first = Create("2026-12-23 150000 Game");
        File.WriteAllText(Path.Combine(_dir, "2026-12-23 150000 Game (2).summary.json"), "{}"); // its CSV was deleted
        var second = Create("2026-12-23 150000 Game");

        Assert.Equal(("2026-12-23 150000 Game.csv", "2026-12-23 150000 Game.summary.json"), first);
        Assert.Equal(("2026-12-23 150000 Game (3).csv", "2026-12-23 150000 Game (3).summary.json"), second);
        Assert.True(RecordingFiles.IsOwnCsv(second.Summary, second.Csv));
    }

    [Theory]
    [InlineData("a.summary.json", "a.csv", true)]
    [InlineData("A.summary.json", "a.CSV", true)]
    [InlineData("a.summary.json", "b.csv", false)] // another recording's
    [InlineData("a.summary.json", "", false)]
    [InlineData("a.json", "a.csv", false)]
    public void OnlyTheCsvNamedAsTheSummary_IsItsOwn(string summary, string csv, bool expected) =>
        Assert.Equal(expected, RecordingFiles.IsOwnCsv(Path.Combine(_dir, summary), csv));

    /// <summary>On a full disk closing the file fails too: that must neither end the app nor leave the file.</summary>
    [Fact]
    public void ACsvThatCannotBeWritten_IsTakenBack()
    {
        var (csv, _) = RecordingFiles.Create(_dir, "Full");
        var writer = new StreamWriter(new FullDisk(csv));
        writer.Write("Time");
        Assert.Throws<IOException>(writer.Flush);

        RecordingFiles.Discard(writer, csv);
        Assert.Empty(Directory.GetFiles(_dir));
    }

    private sealed class FullDisk(Stream file) : MemoryStream
    {
        public override void Write(byte[] buffer, int offset, int count) => throw new IOException("Full");

        public override void Write(ReadOnlySpan<byte> buffer) => throw new IOException("Full");

        public override void Flush() => throw new IOException("Full");

        protected override void Dispose(bool disposing)
        {
            file.Dispose();
            base.Dispose(disposing);
        }
    }

    private (string Csv, string Summary) Create(string name)
    {
        var (csv, summary) = RecordingFiles.Create(_dir, name);
        csv.Dispose();
        return (Path.GetFileName(csv.Name), Path.GetFileName(summary));
    }
}
