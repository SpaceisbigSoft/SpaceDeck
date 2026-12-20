using Microsoft.Extensions.Options;

namespace SpaceDeck.Collector.Logging;

/// <summary>
/// A logger that never throws. Windows' event log can refuse a line (full, or its service is down) and the logger then
/// throws, after the other loggers (the log file) got the line: no log line is worth ending the poll thread or the service.
/// </summary>
public sealed class SafeLogger(ILogger inner) : ILogger
{
    public IDisposable? BeginScope<TState>(TState state)
        where TState : notnull => inner.BeginScope(state);

    public bool IsEnabled(LogLevel logLevel) => inner.IsEnabled(logLevel);

    public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
    {
        try
        {
            inner.Log(logLevel, eventId, state, exception, formatter);
        }
        catch (Exception)
        {
            // Nowhere left to say it.
        }
    }
}

/// <summary>Gives every part of the collector a <see cref="SafeLogger"/>.</summary>
public sealed class SafeLoggerFactory(ILoggerFactory inner) : ILoggerFactory
{
    /// <summary>Registers it in place of the host's own logger factory, with the same providers and filters.</summary>
    public static void Register(IServiceCollection services) =>
        services.AddSingleton<ILoggerFactory>(sp => new SafeLoggerFactory(new LoggerFactory(
            sp.GetServices<ILoggerProvider>(),
            sp.GetRequiredService<IOptionsMonitor<LoggerFilterOptions>>(),
            sp.GetRequiredService<IOptions<LoggerFactoryOptions>>())));

    public ILogger CreateLogger(string categoryName) => new SafeLogger(inner.CreateLogger(categoryName));

    public void AddProvider(ILoggerProvider provider) => inner.AddProvider(provider);

    public void Dispose() => inner.Dispose();
}
