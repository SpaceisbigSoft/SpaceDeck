namespace SpaceDeck.Collector.Stability;

/// <summary>Start-up log line for <see cref="CrashRingRecorder"/>.</summary>
internal static partial class CrashRecorderLog
{
    [LoggerMessage(Level = LogLevel.Warning, Message = "Crash recorder disabled: {Problem}")]
    public static partial void LogDisabled(ILogger logger, string problem);
}
