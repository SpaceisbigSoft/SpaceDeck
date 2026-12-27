using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using SpaceDeck.Collector.GpuHost;
using SpaceDeck.Collector.Polling;
using SpaceDeck.Core.GpuHost;
using SpaceDeck.Core.Model;
using SpaceDeck.Sources.Lhm;

namespace SpaceDeck.Collector.Tests;

public sealed class GpuHostSourceTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "spacedeck-gpuhost-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_dir))
            {
                Directory.Delete(_dir, recursive: true);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Left for Windows to clean up with the temp folder.
        }
    }

    /// <summary>A file with the reader's name that Windows refuses to run (not a program), so every start fails.</summary>
    private string BrokenReader()
    {
        Directory.CreateDirectory(_dir);
        var path = Path.Combine(_dir, GpuHostProtocol.ExeName);
        File.WriteAllText(path, "not a program");
        return path;
    }

    [Fact]
    public void AReaderThatFails_IsStartedAgainAfterGrowingDelays_ThenEveryFewMinutes()
    {
        var time = new ManualTimeProvider();
        var policy = new ChildRestartPolicy([TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(5)], maxCrashes: 3);
        using var source = new GpuHostSource(BrokenReader(), NullLogger.Instance, time, policy);

        source.Open();

        Assert.Equal(SourceStatus.Error, source.Status);
        Assert.Contains("couldn't be started", source.StatusMessage);
        Assert.Contains("restarts in 1 s", source.StatusMessage);
        Assert.Empty(source.Catalog.Sensors);
        source.Read([]);

        time.Advance(TimeSpan.FromSeconds(0.5));
        source.Update();
        Assert.Equal(1, policy.RecentCrashes); // not due yet

        time.Advance(TimeSpan.FromSeconds(0.5));
        source.Update();
        Assert.Equal(2, policy.RecentCrashes);
        Assert.Contains("restarts in 5 s", source.StatusMessage);

        time.Advance(TimeSpan.FromSeconds(5));
        source.Update();
        Assert.True(policy.BackingOff);
        Assert.Equal(SourceStatus.Error, source.Status);
        Assert.Contains("tries again every 5 minutes", source.StatusMessage);
        Assert.Contains("Restart sensors", source.StatusMessage);

        time.Advance(TimeSpan.FromMinutes(4));
        source.Update();
        Assert.Equal(3, policy.RecentCrashes); // waiting

        time.Advance(TimeSpan.FromMinutes(1));
        source.Update();
        Assert.Equal(4, policy.RecentCrashes); // tried again, never given up
        Assert.True(policy.BackingOff);
    }

    [Fact]
    public void WhileTooManyOldReadersWontEnd_NoOtherIsStarted()
    {
        var time = new ManualTimeProvider();
        var policy = new ChildRestartPolicy([TimeSpan.FromMinutes(1)], maxCrashes: 10);
        var stuck = new StuckReaders();
        var gone = false;
        stuck.Add(() => gone);
        for (var i = 1; i < StuckReaders.Max; i++)
        {
            stuck.Add(() => false);
        }

        using var source = new GpuHostSource(BrokenReader(), NullLogger.Instance, time, policy, stuck);
        source.Open();
        time.Advance(GpuHostSource.StuckRecheck);
        source.Update();
        Assert.Equal((SourceStatus.Error, 0), (source.Status, policy.RecentCrashes)); // not even tried
        Assert.Contains("can't be ended", source.StatusMessage, StringComparison.Ordinal);

        gone = true;
        source.Update();
        Assert.Equal(0, policy.RecentCrashes);
        time.Advance(GpuHostSource.StuckRecheck);
        source.Update();
        Assert.Equal(1, policy.RecentCrashes); // tried
    }

    [Fact]
    public void AfterAResume_AReaderWaitingToRestart_IsTriedAtOnce()
    {
        var time = new ManualTimeProvider();
        var policy = new ChildRestartPolicy([TimeSpan.FromMinutes(1)], maxCrashes: 10);
        using var source = new GpuHostSource(BrokenReader(), NullLogger.Instance, time, policy);
        source.Open();
        Assert.Equal(1, policy.RecentCrashes);

        source.OnResumed();
        source.Update();

        Assert.Equal(2, policy.RecentCrashes); // tried now, not a minute later
    }

    [Fact]
    public void TheReader_IsStartedByItsFullPathOnly()
    {
        Assert.Throws<ArgumentException>(() => new GpuHostSource(GpuHostProtocol.ExeName, NullLogger.Instance));
        Assert.Throws<ArgumentException>(() => new GpuHostSource(@"Collector\" + GpuHostProtocol.ExeName, NullLogger.Instance));
    }

    [Fact]
    public void BeforeOpen_ItIsNotOpened_AndDisposingStartsNothing()
    {
        var source = new GpuHostSource(BrokenReader(), NullLogger.Instance);

        Assert.Equal(SourceStatus.NotOpened, source.Status);
        Assert.Null(source.StatusMessage);
        Assert.Equal(GpuHostSource.SourceName, source.Name);
        source.Dispose();
        source.Dispose();
    }

    [Fact]
    public void Factory_WithTheReaderPresent_ReadsGpusThroughIt_AndNotInTheCollector()
    {
        var sources = new DefaultSensorSourceFactory(gpuHostPath: BrokenReader()).Create(new CollectorOptions());

        Assert.Collection(sources,
            s => Assert.False(Assert.IsType<LhmSource>(Assert.IsType<HardwareThreadSource>(s).Inner).Options.Gpu),
            s => Assert.IsType<GpuHostSource>(s));
        DisposeAll(sources);
    }

    [Fact]
    public void Factory_WithoutTheReader_ReadsGpusInTheCollector()
    {
        var missing = Path.Combine(_dir, GpuHostProtocol.ExeName);

        var sources = new DefaultSensorSourceFactory(gpuHostPath: missing).Create(new CollectorOptions());

        var options = Assert.IsType<LhmSource>(Assert.IsType<HardwareThreadSource>(Assert.Single(sources)).Inner).Options;
        Assert.True(options.Gpu);
        Assert.Contains($"{GpuHostProtocol.ExeName} is missing", options.Note, StringComparison.Ordinal); // told in the app, not only in the log
        DisposeAll(sources);
    }

    [Theory]
    [InlineData(GpuReaderMode.InCollector, true)]
    [InlineData(GpuReaderMode.Off, false)]
    public void Factory_FollowsTheSetting(GpuReaderMode mode, bool gpuInCollector)
    {
        var sources = new DefaultSensorSourceFactory(gpuHostPath: BrokenReader()).Create(new CollectorOptions { GpuReader = mode });

        Assert.Equal(gpuInCollector, Assert.IsType<LhmSource>(Assert.IsType<HardwareThreadSource>(Assert.Single(sources)).Inner).Options.Gpu);
        DisposeAll(sources);
    }

    [Theory]
    [InlineData(GpuReaderMode.SeparateProcess)]
    [InlineData(GpuReaderMode.InCollector)]
    public void Factory_SwitchedOff_ReadsNoGpus_AndLeavesMemoryTemperaturesToTheirSwitch(GpuReaderMode mode)
    {
        var sources = new DefaultSensorSourceFactory(gpuHostPath: BrokenReader()).Create(
            new CollectorOptions { GpuReader = mode, GpuEnabled = false, MemoryTemperaturesEnabled = false });

        var options = Assert.IsType<LhmSource>(Assert.IsType<HardwareThreadSource>(Assert.Single(sources)).Inner).Options;
        Assert.False(options.Gpu);
        Assert.True(options.Memory);
        Assert.False(options.MemoryTemperatures);
        DisposeAll(sources);
    }

    [Theory]
    [InlineData("SeparateProcess", GpuReaderMode.SeparateProcess)]
    [InlineData("InCollector", GpuReaderMode.InCollector)]
    [InlineData("off", GpuReaderMode.Off)]
    public void TheSetting_IsReadFromCollectorJsonByName(string value, GpuReaderMode expected)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["Collector:GpuReader"] = value })
            .Build();

        var options = configuration.GetSection(CollectorOptions.SectionName).Get<CollectorOptions>();

        Assert.Equal(expected, options?.GpuReader);
    }

    [Fact]
    public void TheSetting_DefaultsToASeparateProcess()
    {
        Assert.Equal(GpuReaderMode.SeparateProcess, new CollectorOptions().GpuReader);
    }

    private static void DisposeAll(IEnumerable<ISensorSource> sources)
    {
        foreach (var source in sources)
        {
            source.Dispose();
        }
    }
}
