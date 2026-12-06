using System.Globalization;
using System.Xml;
using System.Xml.Linq;

namespace SpaceDeck.Core.Stability;

/// <summary>
/// One Windows event log record, from its XML (<c>EventRecord.ToXml()</c>): the System part and the event data.
/// Platform-neutral so the decoding is tested with sample events.
/// </summary>
/// <param name="Provider">The provider name, e.g. <c>Microsoft-Windows-Kernel-Power</c>.</param>
/// <param name="Level">1 critical, 2 error, 3 warning, 4 information (0 when missing).</param>
/// <param name="Data">The <c>EventData/Data</c> elements in order: name (null when unnamed) and text.</param>
public sealed record SystemEvent(
    string Provider,
    int EventId,
    DateTimeOffset TimeCreated,
    long RecordId,
    int Level,
    IReadOnlyList<KeyValuePair<string?, string>> Data)
{
    /// <summary>The text of the data element with this name (case-insensitive), or null.</summary>
    public string? Named(string name)
    {
        foreach (var (key, value) in Data)
        {
            if (string.Equals(key, name, StringComparison.OrdinalIgnoreCase))
            {
                return value;
            }
        }

        return null;
    }

    /// <summary>The text of the n-th data element (0-based), or null.</summary>
    public string? At(int index) => index >= 0 && index < Data.Count ? Data[index].Value : null;

    public long TimeUnixMs => TimeCreated.ToUnixTimeMilliseconds();

    /// <summary>Reads an event's XML. Null when it isn't an event (no provider, id or time).</summary>
    public static SystemEvent? Parse(string? xml)
    {
        if (string.IsNullOrWhiteSpace(xml))
        {
            return null;
        }

        XDocument document;
        try
        {
            // No DTDs, no external resources: the text comes from the event log, but never trust a parser with more.
            using var reader = XmlReader.Create(new StringReader(xml), new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null });
            document = XDocument.Load(reader);
        }
        catch (XmlException)
        {
            return null;
        }

        var root = document.Root;
        var system = Child(root, "System");
        var provider = Child(system, "Provider")?.Attribute("Name")?.Value;
        var eventIdText = Child(system, "EventID")?.Value;
        var timeText = Child(system, "TimeCreated")?.Attribute("SystemTime")?.Value;
        if (provider is null
            || !int.TryParse(eventIdText, NumberStyles.Integer, CultureInfo.InvariantCulture, out var eventId)
            || !DateTimeOffset.TryParse(timeText, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var time))
        {
            return null;
        }

        _ = long.TryParse(Child(system, "EventRecordID")?.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var recordId);
        _ = int.TryParse(Child(system, "Level")?.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var level);

        var data = new List<KeyValuePair<string?, string>>();
        var eventData = Child(root, "EventData");
        if (eventData is not null)
        {
            foreach (var element in eventData.Elements().Where(e => e.Name.LocalName == "Data"))
            {
                data.Add(new KeyValuePair<string?, string>(element.Attribute("Name")?.Value, element.Value));
            }
        }

        return new SystemEvent(provider, eventId, time, recordId, level, data);
    }

    /// <summary>The first child element with this local name, whatever its namespace.</summary>
    private static XElement? Child(XElement? parent, string localName) =>
        parent?.Elements().FirstOrDefault(e => e.Name.LocalName == localName);
}
