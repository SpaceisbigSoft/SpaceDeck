namespace SpaceDeck.Collector;

/// <summary>Start-up log line for <see cref="SpaceDeck.Sources.Lhm.SystemChecks.DllSearch"/>.</summary>
internal static partial class DllSearchLog
{
    [LoggerMessage(Level = LogLevel.Error, Message = "DLL search not restricted: {Problem}")]
    public static partial void LogNotRestricted(ILogger logger, string problem);
}
