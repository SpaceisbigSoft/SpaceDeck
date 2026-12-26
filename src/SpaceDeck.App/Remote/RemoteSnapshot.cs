using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Media;
using SpaceDeck.App.Services;
using SpaceDeck.App.Themes;
using SpaceDeck.App.ViewModels;
using SpaceDeck.Core.Dashboards;
using SpaceDeck.Core.Export;
using SpaceDeck.Core.Formatting;
using SpaceDeck.Core.Model;

namespace SpaceDeck.App.Remote;

/// <summary>
/// Builds the JSON the web client needs, on the UI thread (sensors and dashboards live there): the full state
/// (skin, dashboards, sensor names, tile extras) and the compact per-reading value frame.
/// </summary>
internal static class RemoteSnapshot
{
    /// <summary>The hardware id <see cref="SensorStore"/> gives calculated sensors.</summary>
    private const string CalculatedHardwareId = "calc";

    private static readonly JsonSerializerOptions TileOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() },
    };

    public static string State(SensorStore store, IReadOnlyList<DashboardDocumentViewModel> dashboards, FanProfileService fans, RemoteSettings remote, Core.Status.StatusLine status, bool newLook, long revision)
    {
        using var buffer = new MemoryStream();
        using (var w = new Utf8JsonWriter(buffer))
        {
            w.WriteStartObject();
            w.WriteString("tempUnit", store.TemperatureUnit == TemperatureUnit.Fahrenheit ? "F" : "C");
            var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            w.WriteNumber("serverNowMs", now);
            w.WriteNumber("bootMs", now - Environment.TickCount64);
            w.WriteNumber("pollMs", store.PollIntervalMs);
            w.WriteNumber("rev", revision);
            WriteSince(w, store);
            w.WriteBoolean("controls", remote.AllowControl);
            w.WriteString("dec", CultureInfo.CurrentCulture.NumberFormat.NumberDecimalSeparator); // for the few numbers the page writes itself
            w.WriteString("clock", Appearance.ClockFormat);
            w.WriteBoolean("newLook", newLook);
            WriteStatus(w, status, newLook);

            WriteSkin(w);

            w.WriteStartArray("profiles");
            foreach (var config in fans.Configs)
            {
                w.WriteStringValue(config.Name);
            }

            w.WriteEndArray();
            w.WriteString("profile", fans.LastProfile);

            w.WriteStartObject("sensors");
            foreach (var s in store.Sensors.Concat(store.CoreLoadItems)) // sections show those
            {
                w.WriteStartObject(s.Id);
                w.WriteString("n", s.Name);
                w.WriteString("g", s.GroupName);
                w.WriteString("k", s.Kind.ToString());
                w.WriteString("u", s.Unit);
                if (s.Nominal is { } nominal)
                {
                    Number(w, "nom", nominal);
                }

                Number(w, "max", s.ScaleMaximum);
                w.WriteEndObject();
            }

            w.WriteEndObject();

            w.WriteStartArray("dashboards");
            foreach (var dashboard in dashboards)
            {
                w.WriteStartObject();
                w.WriteString("id", dashboard.Id);
                w.WriteString("name", dashboard.Name);
                w.WritePropertyName("tiles");
                JsonSerializer.Serialize(w, dashboard.Document.Tiles.Select(t => Shown(t, store)), TileOptions);
                w.WriteStartObject("extras");
                foreach (var tile in dashboard.Document.Tiles)
                {
                    WriteExtras(w, tile, store, newLook);
                }

                w.WriteEndObject();
                if (newLook)
                {
                    WriteMissingNames(w, dashboard);
                }

                w.WriteEndObject();
            }

            w.WriteEndArray();
            w.WriteEndObject();
        }

        return Encoding.UTF8.GetString(buffer.ToArray());
    }

    /// <summary>
    /// The tile with the sensors it shows now, "" for one whose device is gone: the page goes by the ids alone, and a text
    /// tile by their places. Without the picture's path on this PC, which the page has no use for.
    /// </summary>
    internal static TileSpec Shown(TileSpec tile, SensorStore store)
    {
        if (tile.Media is not null)
        {
            var id = tile.Id;
            tile = tile.Clone();
            (tile.Id, tile.Media) = (id, null);
        }

        if (TileSpec.NeedsNoSensor(tile.Type))
        {
            return tile;
        }

        List<string> ids = [.. tile.Sensors.Select(id => TileDevices.SensorFor(tile, id, store)?.Id ?? "")];
        if (ids.SequenceEqual(tile.Sensors, StringComparer.Ordinal))
        {
            return tile;
        }

        var copy = tile.Clone();
        copy.Id = tile.Id;
        copy.Sensors = ids;
        return copy;
    }

    /// <summary>"missing": tile id → the names of its sensors that aren't there, by place.</summary>
    private static void WriteMissingNames(Utf8JsonWriter w, DashboardDocumentViewModel dashboard)
    {
        w.WriteStartObject("missing");
        foreach (var tile in dashboard.Tiles.Where(t => t.MissingCount > 0))
        {
            w.WriteStartArray(tile.Id);
            foreach (var (_, missing) in tile.Slots())
            {
                w.WriteStringValue(missing?.Name);
            }

            w.WriteEndArray();
        }

        w.WriteEndObject();
    }

    /// <summary>"st": the status line, [severity, text]; only in the new look.</summary>
    private static void WriteStatus(Utf8JsonWriter w, Core.Status.StatusLine status, bool newLook)
    {
        if (newLook)
        {
            w.WriteStartArray("st");
            w.WriteStringValue(status.Severity.ToString());
            w.WriteStringValue(status.Text);
            w.WriteEndArray();
        }
    }

    /// <summary>"since": when the readings stopped (Unix ms); left out while they come in.</summary>
    private static void WriteSince(Utf8JsonWriter w, SensorStore store)
    {
        if (store.StaleSince is { } since)
        {
            w.WriteNumber("since", since.ToUnixTimeMilliseconds());
        }
    }

    /// <summary>
    /// One frame per reading: id → [value, text, level, min text, max text], and 1 at the end for a value that
    /// is only repeated (<see cref="SensorItem.IsRepeated"/>): the page shows it and draws no point for it. One more without values when the readings stop.
    /// "rev" is the state's revision the frame belongs to, "fp" the active fan profile. In the new look also "st", the status line, and "b", per tile what its bars show (<see cref="WriteBars"/>).
    /// </summary>
    public static string Values(SensorStore store, long timestampUnixMs, IReadOnlyList<DashboardDocumentViewModel> dashboards, Core.Status.StatusLine status, bool newLook, long revision, string? profile)
    {
        using var buffer = new MemoryStream();
        using (var w = new Utf8JsonWriter(buffer))
        {
            w.WriteStartObject();
            w.WriteNumber("t", timestampUnixMs);
            w.WriteNumber("rev", revision);
            w.WriteString("fp", profile);
            WriteSince(w, store);
            w.WriteStartObject("v");
            foreach (var s in store.Sensors.Concat(store.CoreLoadItems))
            {
                w.WriteStartArray(s.Id);
                if (s.Value is { } v && float.IsFinite(v))
                {
                    w.WriteNumberValue(v);
                }
                else
                {
                    w.WriteNullValue();
                }

                w.WriteStringValue(s.DisplayValue);
                w.WriteNumberValue((int)s.Level);
                w.WriteStringValue(s.DisplayMin);
                w.WriteStringValue(s.DisplayMax);
                if (s.IsRepeated)
                {
                    w.WriteNumberValue(1);
                }

                w.WriteEndArray();
            }

            w.WriteEndObject();
            WriteStatus(w, status, newLook);
            if (newLook)
            {
                w.WriteStartObject("b");
                foreach (var dashboard in dashboards)
                {
                    foreach (var tile in dashboard.Tiles)
                    {
                        // While "Choose rows…" is open the tile shows rows the page doesn't have: no marks rather than another row's.
                        if (dashboard.Document.Tiles.Contains(tile.Spec))
                        {
                            WriteBars(w, tile, store);
                        }
                    }
                }

                w.WriteEndObject();
            }

            w.WriteEndObject();
        }

        return Encoding.UTF8.GetString(buffer.ToArray());
    }

    /// <summary>
    /// Tile id → one row per sensor in the tile's order (sections: row by row; core maps: cell by cell), decided by the same
    /// rules as on the PC (<see cref="ReadingStates"/>): [state 0–3 (<see cref="Core.Readings.BarState"/>), position 0–1, limit mark 0–1,
    /// text at the start, at the end, in the middle, the limit in words, the state in words, words for a short row in place of the
    /// value, the full words, scale start, scale end].
    /// </summary>
    private static void WriteBars(Utf8JsonWriter w, TileViewModel tile, SensorStore store)
    {
        IEnumerable<(SensorItem? Sensor, MissingRow? Missing, IReadOnlyList<SensorItem>? Total)> rows = tile.Type switch
        {
            WidgetType.Section => tile.Section!.Plan.Rows.SelectMany(r => r.Values.OfType<SensorItem>().Select(s => ((SensorItem?)s, (MissingRow?)null, r.Total))),
            WidgetType.CoreMap => CoreMap.Describe(store.Sensors, tile.Spec.Metric).Groups.SelectMany(g => g.Cells).Select(c => ((SensorItem?)c.Sensor, (MissingRow?)null, (IReadOnlyList<SensorItem>?)null)),
            _ when TileSpec.NeedsNoSensor(tile.Type) => [],
            _ => tile.Slots().Select(s => (s.Sensor, s.Missing, (IReadOnlyList<SensorItem>?)null)),
        };
        w.WriteStartArray(tile.Id);
        foreach (var (sensor, missing, total) in rows)
        {
            w.WriteStartArray();
            if (sensor is null)
            {
                WriteRow(w, default, null, null, missing?.State, "");
            }
            else
            {
                var sum = total is not null && total.All(t => t.Value is not null) ? total.Sum(t => (double)t.Value!.Value) : (double?)null;
                var facts = ReadingStates.FactsOf(sensor, tile.Spec, sum);
                var state = ReadingStates.StateOf(sensor, facts).State;
                var scale = ReadingStates.ScaleOf(facts, store.Display);
                var position = scale.HasScale ? scale.PositionOf(sensor.Value) : null;
                if (position is { } share && sensor.Kind == SensorKind.Fan && tile.Spec.ScaleMax is null)
                {
                    position = FanScale.ShownShare(sensor, share); // full a little earlier, as on the PC (ReadingBar)
                }

                WriteRow(w, state, scale, position,
                    store.IsStale ? null : sensor.State, ReadingStates.WordsOf(state, sensor, facts)); // all stopped: one line at the top says it, the tiles only a dash
            }

            w.WriteEndArray();
        }

        w.WriteEndArray();
    }

    private static void WriteRow(Utf8JsonWriter w, Core.Readings.BarState state, Core.Readings.ReadingScale? scale, double? position, ReadingState? says, string stateWords)
    {
        var isShown = scale is { HasScale: true };
        var words = says is null or { Kind: ReadingStateKind.Live } ? null : says;
        w.WriteNumberValue((int)state);
        NumberValue(w, position);
        NumberValue(w, isShown ? scale!.Mark : null);
        w.WriteStringValue(scale?.MinimumText);
        w.WriteStringValue(scale?.MaximumText);
        w.WriteStringValue(scale?.MiddleText);
        w.WriteStringValue(scale?.LimitTextFor(state));
        w.WriteStringValue(stateWords);
        w.WriteStringValue(words?.ShortText);
        w.WriteStringValue(words is { Kind: ReadingStateKind.NotFound or ReadingStateKind.SwitchedOff } ? words.Device : words?.Text);
        NumberValue(w, isShown ? scale!.Minimum : null);
        NumberValue(w, isShown ? scale!.Maximum : null);
    }

    private static void NumberValue(Utf8JsonWriter w, double? value)
    {
        if (value is { } v && double.IsFinite(v))
        {
            w.WriteNumberValue(Math.Round(v, 4));
        }
        else
        {
            w.WriteNullValue();
        }
    }

    /// <summary>
    /// The last <paramref name="seconds"/> of each sensor's live history, copied: on the UI thread, and <see cref="History"/>
    /// writes it on any other (an hour of many sensors takes too long there).
    /// </summary>
    public static IReadOnlyList<HistorySamples> Samples(SensorStore store, IEnumerable<string> ids, int seconds)
    {
        var since = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() - (Math.Clamp(seconds, 10, 3600) * 1000L);
        var result = new List<HistorySamples>();
        foreach (var id in ids.Distinct(StringComparer.Ordinal).Take(64))
        {
            if (!store.SensorsById.TryGetValue(id, out var sensor))
            {
                continue;
            }

            var times = new List<long>();
            var values = new List<float>();
            sensor.History.ForEach((t, v) =>
            {
                if (t >= since)
                {
                    times.Add(t);
                    values.Add(v);
                }
            });
            result.Add(new HistorySamples(id, times, values));
        }

        return result;
    }

    /// <summary>What the page gets of <see cref="Samples"/>: id → [[t…], [v…]]. Any thread.</summary>
    public static string History(IReadOnlyList<HistorySamples> samples)
    {
        using var buffer = new MemoryStream();
        using (var w = new Utf8JsonWriter(buffer))
        {
            w.WriteStartObject();
            foreach (var (id, times, values) in samples)
            {
                w.WriteStartArray(id);
                w.WriteStartArray();
                foreach (var t in times)
                {
                    w.WriteNumberValue(t);
                }

                w.WriteEndArray();
                w.WriteStartArray();
                foreach (var v in values)
                {
                    if (float.IsFinite(v))
                    {
                        w.WriteNumberValue(v);
                    }
                    else
                    {
                        w.WriteNullValue();
                    }
                }

                w.WriteEndArray();
                w.WriteEndArray();
            }

            w.WriteEndObject();
        }

        return Encoding.UTF8.GetString(buffer.ToArray());
    }

    /// <summary>
    /// The hardware and every sensor's current reading for <c>/data.json</c> and <c>/metrics</c>, as the user names them.
    /// Hidden sensors are included (an integration should see what the hardware reports, as with LHM itself);
    /// calculated sensors go under a "Calculated" hardware.
    /// </summary>
    public static (IReadOnlyList<HardwareInfo> Hardware, IReadOnlyList<ExportSensor> Sensors) Export(SensorStore store)
    {
        var sensors = store.Sensors
            .Select(s => new ExportSensor(s.Id, s.HardwareId, s.Name, s.Kind, s.Unit, s.Value, s.Min, s.Max))
            .ToList();
        var hardware = store.Hardware.ToList();
        if (sensors.Any(s => s.HardwareId == CalculatedHardwareId) && hardware.All(h => h.Id != CalculatedHardwareId))
        {
            hardware.Add(new HardwareInfo(CalculatedHardwareId, "Calculated", HardwareKind.Other, null, CalculatedHardwareId));
        }

        return (hardware, sensors);
    }

    /// <summary>Things a tile shows that the desktop works out from live sensors: core cells, throughput, fan duty.</summary>
    private static void WriteExtras(Utf8JsonWriter w, TileSpec tile, SensorStore store, bool newLook)
    {
        if (!TileSpec.NeedsNoSensor(tile.Type) && tile.Sensors.Count > 0 && tile.Sensors.All(id => TileDevices.SensorFor(tile, id, store) is null)
            && SwitchedOffState(tile, store) is { } off)
        {
            w.WriteStartObject(tile.Id);
            w.WriteString("state", off.TextWithDevice);
            w.WriteEndObject();
            return;
        }

        // The classic page only says more than before 0.3 where another card has the sensor's id: it used to show that card's reading.
        if (TileDevices.IsSingleSensor(tile.Type) && TileDevices.Of(tile, store) is { } device && TileDevices.SensorFor(tile, store) is null
            && (newLook || store.SensorsById.ContainsKey(tile.Sensors[0])))
        {
            var state = store.StateOfMissing(device.Kind, device.Name is { } name ? Core.Formatting.DisplayNames.Short(name) : null);
            w.WriteStartObject(tile.Id);
            w.WriteString("state", state.TextWithDevice);
            w.WriteEndObject();
            return;
        }

        switch (tile.Type)
        {
            case WidgetType.CoreMap:
                var layout = CoreMap.Describe(store.Sensors, tile.Metric);
                w.WriteStartObject(tile.Id);
                Number(w, "low", layout.Low);
                Number(w, "high", layout.High);
                w.WriteStartArray("groups");
                foreach (var group in layout.Groups)
                {
                    w.WriteStartObject();
                    w.WriteString("label", group.Label);
                    w.WriteStartArray("cells");
                    foreach (var cell in group.Cells)
                    {
                        w.WriteStartArray();
                        w.WriteStringValue(cell.Sensor.Id);
                        w.WriteStringValue(cell.Label);
                        w.WriteEndArray();
                    }

                    w.WriteEndArray();
                    w.WriteEndObject();
                }

                w.WriteEndArray();
                w.WriteEndObject();
                break;

            case WidgetType.Throughput:
                w.WriteStartArray(tile.Id);
                foreach (var s in store.Sensors.Where(s => s.Kind == SensorKind.Throughput && !s.IsHidden
                                                            && s.HardwareKind is HardwareKind.Network or HardwareKind.Storage))
                {
                    w.WriteStringValue(s.Id);
                }

                w.WriteEndArray();
                break;

            case WidgetType.Section:
                var plan = Sections.Plan(tile, store.Sensors, boardName: store.MotherboardName, firstNames: store.Customizations.FirstHardware);
                w.WriteStartObject(tile.Id);
                w.WriteString("title", plan.Kind.Title);
                if (ViewModels.SectionTile.StateOf(plan, store) is { HasValue: false } state
                    && (newLook || plan.IsMissing || state.Kind == ReadingStateKind.SwitchedOff))
                {
                    w.WriteString("state", state.TextWithDevice); // shown when there are no rows
                }

                if (plan.HardwareName is { } hardwareName)
                {
                    w.WriteString("name", hardwareName);
                }

                w.WriteStartArray("rows");
                foreach (var row in plan.Rows)
                {
                    w.WriteStartObject();
                    w.WriteString("label", row.Label);
                    w.WriteBoolean("heading", row.IsHeading);
                    w.WriteBoolean("gap", row.GapBefore);
                    w.WriteStartArray("ids");
                    foreach (var sensor in row.Values)
                    {
                        if (sensor is null)
                        {
                            w.WriteNullValue();
                        }
                        else
                        {
                            w.WriteStringValue(sensor.Id);
                        }
                    }

                    w.WriteEndArray();
                    w.WriteEndObject();
                }

                w.WriteEndArray();
                w.WriteEndObject();
                break;

            case WidgetType.Fans:
                var rows = FanRow.Build(store.Sensors).ToList();
                w.WriteStartObject(tile.Id);
                foreach (var id in Shown(tile, store).Sensors)
                {
                    if (rows.FirstOrDefault(r => r.Fan.Id == id)?.Duty is { } duty)
                    {
                        w.WriteString(id, duty.Id);
                    }
                }

                w.WriteEndObject();
                break;
        }
    }

    /// <summary>What a tile without any of its sensors says when the first of them is only switched off, as on the PC; else null.</summary>
    private static ReadingState? SwitchedOffState(TileSpec tile, SensorStore store)
    {
        var device = TileDevices.Of(tile, tile.Sensors[0], store);
        var kind = device?.Kind ?? ReadingState.KindOfId(tile.Sensors[0]);
        var name = device?.Name ?? store.Customizations.Known(tile.Sensors[0])?.Hardware;
        return store.IsSwitchedOff(kind) ? ReadingState.SwitchedOff(name is null ? null : Core.Formatting.DisplayNames.Short(name)) : null;
    }

    /// <summary>JSON has no NaN/Infinity: write null instead of throwing.</summary>
    private static void Number(Utf8JsonWriter w, string name, double value)
    {
        if (double.IsFinite(value))
        {
            w.WriteNumber(name, value);
        }
        else
        {
            w.WriteNull(name);
        }
    }

    private static void WriteSkin(Utf8JsonWriter w)
    {
        w.WriteStartObject("skin");
        foreach (var (name, key) in new[]
        {
            ("bg", "Skin.Background"), ("surface", "Skin.Surface"), ("text", "Skin.Text"), ("muted", "Skin.TextMuted"),
            ("faint", "Skin.TextFaint"), ("accent", "Skin.Accent"), ("onAccent", "Skin.OnAccent"), ("track", "Skin.Track"),
            ("rule", "Skin.Rule"), ("grid", "Skin.Grid"), ("ok", "Skin.Ok"), ("warning", "Skin.Warning"), ("critical", "Skin.Critical"),
            ("fullLoad", "Skin.FullLoad.Quiet"),
            ("cardBg", "Skin.Card.Background"), ("cardBorder", "Skin.Card.Border"),
        })
        {
            w.WriteString(name, Css(SkinManager.Brush(key)));
        }

        w.WriteStartArray("series");
        for (var i = 0; i < 6; i++)
        {
            w.WriteStringValue(Css(SkinManager.Brush($"Skin.Series.{i}")));
        }

        w.WriteEndArray();
        w.WriteString("fontDisplay", Font("Skin.Font.Display"));
        w.WriteString("fontBody", Font("Skin.Font.Body"));
        w.WriteString("fontMono", Font("Skin.Font.Mono"));
        var border = Application.Current?.TryFindResource("Skin.Card.BorderThickness") is Thickness t ? t : new Thickness(0, 1, 0, 0);
        w.WriteString("cardBorderWidth", string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{border.Top:0.#}px {border.Right:0.#}px {border.Bottom:0.#}px {border.Left:0.#}px"));
        w.WriteNumber("radius", Application.Current?.TryFindResource("Skin.Card.Radius") is CornerRadius r ? r.TopLeft : 0);
        w.WriteEndObject();

        static string Font(string key) =>
            Application.Current?.TryFindResource(key) is FontFamily f ? f.Source : "Segoe UI";
    }

    private static string Css(Brush brush) =>
        brush is SolidColorBrush { Color: var c }
            ? $"rgba({c.R},{c.G},{c.B},{(c.A / 255.0).ToString("0.###", System.Globalization.CultureInfo.InvariantCulture)})"
            : "gray";
}

/// <summary>One sensor's samples, oldest first; a missing one is NaN.</summary>
internal sealed record HistorySamples(string Id, IReadOnlyList<long> Times, IReadOnlyList<float> Values);
