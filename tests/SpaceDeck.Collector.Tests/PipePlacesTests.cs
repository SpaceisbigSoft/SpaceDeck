using Microsoft.Extensions.Hosting;
using SpaceDeck.Collector.Pipe;
using SpaceDeck.Core.Model;
using SpaceDeck.Core.Protocol;

namespace SpaceDeck.Collector.Tests;

/// <summary>What one client of the app pipe can cost: its place, and what waits for it. Without a pipe.</summary>
public sealed class PipePlacesTests
{
    private const int Max = PipeServer.MaxSessions;

    private static ClientAccess Client(string sid, bool mayChange) =>
        new(mayChange ? null : "no", "test", new PipeClientToken(sid, false, 1));

    private static ClientAccess[] Clients(int count, string sid, bool mayChange = false) => [.. Enumerable.Range(0, count).Select(_ => Client(sid, mayChange))];

    [Fact]
    public void OneAccount_CantTakeEveryPlace()
    {
        Assert.True(ClientPlaces.HasPlace(Clients(11, "a"), Client("a", false), Max));
        Assert.False(ClientPlaces.HasPlace(Clients(12, "a"), Client("a", false), Max));
        Assert.True(ClientPlaces.HasPlace(Clients(12, "a"), Client("b", false), Max));
    }

    [Fact]
    public void TheLastPlaces_AreForClientsThatMayChangeThings()
    {
        ClientAccess[] others = [.. Clients(12, "a"), .. Clients(12, "b"), .. Clients(4, "c")];
        Assert.False(ClientPlaces.HasPlace(others, Client("d", false), Max));
        Assert.True(ClientPlaces.HasPlace(others, Client("me", true), Max));
        Assert.True(ClientPlaces.HasPlace([.. others, .. Clients(3, "me", true)], Client("me", true), Max));
        Assert.False(ClientPlaces.HasPlace([.. others, .. Clients(4, "me", true)], Client("me", true), Max));
    }

    [Fact]
    public void ASlowClient_HasOnlyTheNewestOfEachStatusWaiting()
    {
        var queue = new ControlQueue();
        queue.Enqueue(new HelloMessage(4, "0.3.0", 1000));
        for (var i = 0; i < 1000; i++)
        {
            queue.Enqueue(new SourceStatusMessage([new SourceStatusEntry("lhm", SourceStatus.Ok, $"{i}")]));
            queue.Enqueue(Status(i));
            queue.Enqueue(new CatalogMessage(new SensorCatalog(i, [], [])));
        }

        Assert.Equal(4, queue.Count);
        Assert.IsType<HelloMessage>(queue.TryTake());
        Assert.Equal("999", Assert.IsType<SourceStatusMessage>(queue.TryTake()).Sources[0].Message);
        Assert.Equal(999, Assert.IsType<CollectorStatusMessage>(queue.TryTake()).PollIntervalMs);
        Assert.Equal(999, Assert.IsType<CatalogMessage>(queue.TryTake()).Catalog.Version);
        Assert.Null(queue.TryTake());
    }

    [Fact]
    public void AnswersAreNeverDropped_AndAnOlderCatalogDoesntReplaceANewerOne()
    {
        var queue = new ControlQueue();
        var refusal = Status(1) with { ChangesRefused = "no", ConfigError = "no" };
        queue.Enqueue(refusal);
        queue.Enqueue(new HistoryResponse(1, [], [], []));
        queue.Enqueue(new HistoryResponse(2, [], [], []));
        queue.Enqueue(new CatalogMessage(new SensorCatalog(3, [], [])));
        queue.Enqueue(new CatalogMessage(new SensorCatalog(2, [], [])));
        queue.Enqueue(Status(2) with { ConfigError = "couldn't save" });
        queue.Enqueue(Status(3) with { ConfigError = "couldn't save it either" });
        queue.Enqueue(Status(4));
        queue.Enqueue(Status(5));

        Assert.Same(refusal, queue.TryTake());
        Assert.Equal(1, Assert.IsType<HistoryResponse>(queue.TryTake()).RequestId);
        Assert.Equal(2, Assert.IsType<HistoryResponse>(queue.TryTake()).RequestId);
        Assert.Equal(3, Assert.IsType<CatalogMessage>(queue.TryTake()).Catalog.Version);
        Assert.Equal(3, Assert.IsType<CollectorStatusMessage>(queue.TryTake()).PollIntervalMs);
        Assert.Equal(5, Assert.IsType<CollectorStatusMessage>(queue.TryTake()).PollIntervalMs);
        Assert.Null(queue.TryTake());
    }

    private static CollectorStatusMessage Status(int interval) => new(interval, false, false, false, 3600, true, true, "", null);

    [Fact]
    public async Task ABackgroundServiceThatFails_IsFound_OneThatStopsIsNot()
    {
        using var failing = new Service(() => throw new InvalidOperationException("odd"));
        using var fine = new Service(() => { });
        await fine.StartAsync(CancellationToken.None);
        try
        {
            await failing.StartAsync(CancellationToken.None);
            await failing.ExecuteTask!;
        }
        catch (InvalidOperationException)
        {
            // The failure this is about.
        }

        await fine.ExecuteTask!;
        Assert.Null(FailedServices.Find([fine]));
        var found = FailedServices.Find([fine, failing]);
        Assert.Equal((nameof(Service), "odd"), (found?.Name, found?.Error.Message));
    }

    private sealed class Service(Action run) : BackgroundService
    {
        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            await Task.Yield();
            run();
        }
    }
}
