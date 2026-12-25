namespace SpaceDeck.Collector;

/// <summary>
/// A background service that ends with an unexpected error makes the host stop cleanly, which Windows takes for a wanted
/// stop: the collector would stay off for good. Whoever stops the host asks here first.
/// </summary>
internal static partial class FailedServices
{
    /// <summary>The first background service that ended with an error; null when none did.</summary>
    public static (string Name, Exception Error)? Find(IEnumerable<IHostedService> services)
    {
        ArgumentNullException.ThrowIfNull(services);
        foreach (var service in services.OfType<BackgroundService>())
        {
            if (service.ExecuteTask is { IsFaulted: true, Exception: { } error })
            {
                return (service.GetType().Name, error.GetBaseException());
            }
        }

        return null;
    }

    /// <summary>
    /// The failed service to end the collector for, so that Windows starts it again; null for none. Not in a restart loop: then it
    /// is what keeps failing. Asked when the host stops, not at the start: a loop is over after a while, and weeks later a
    /// service that fails once must not leave the collector off.
    /// </summary>
    public static (string Name, Exception Error)? FindToRestartFor(IEnumerable<IHostedService> services)
    {
        var all = services.ToList();
        return all.OfType<Polling.PollingService>().Any(p => p.IsInRestartLoop) ? null : Find(all);
    }

    [LoggerMessage(Level = LogLevel.Critical, Message = "{Service} ended with an error; the collector ends so that Windows starts it again.")]
    public static partial void LogFailed(ILogger logger, Exception ex, string service);
}
