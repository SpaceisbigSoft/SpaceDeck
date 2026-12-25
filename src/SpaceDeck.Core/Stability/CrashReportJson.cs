using System.Text.Json;
using System.Text.Json.Serialization;
using SpaceDeck.Core.Protocol;

namespace SpaceDeck.Core.Stability;

/// <summary>
/// Crash reports on disk (<c>%ProgramData%\SpaceDeck\crash-reports\crash-&lt;id&gt;.json</c>): indented JSON, enums by
/// name, so a user can read or share one as is.
/// </summary>
public static class CrashReportJson
{
    /// <summary>Largest report file read (a report with 400 sensors is about 100 KB).</summary>
    public const long MaxFileBytes = 4 * 1024 * 1024;

    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals,
        Converters = { new JsonStringEnumConverter() },
    };

    /// <summary>The file name for a report: <c>crash-&lt;id&gt;.json</c>.</summary>
    public static string FileName(string id) => $"crash-{id}.json";

    public static string Serialize(CrashReport report) => JsonSerializer.Serialize(report, Options);

    /// <summary>A report from its JSON, or null when the text isn't one (damaged, or not a report).</summary>
    public static CrashReport? Deserialize(string json)
    {
        try
        {
            var report = JsonSerializer.Deserialize<CrashReport>(json, Options);

            // What a damaged or hand-edited file may leave out: never null for the app.
            return report is null || string.IsNullOrEmpty(report.Id) ? null : report with
            {
                BugCheckParameters = report.BugCheckParameters ?? [0, 0, 0, 0],
                ParameterNotes = report.ParameterNotes is { } notes ? [.. notes.Select(n => n ?? "")] : ["", "", "", ""],
                Sensors = report.Sensors is { } sensors
                    ? [.. sensors.Where(s => s is not null).Select(s => s with { Id = s.Id ?? "", Name = s.Name ?? s.Id ?? "", Hardware = s.Hardware ?? "" })]
                    : [],
                Cause = report.Cause ?? "",
            };
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
