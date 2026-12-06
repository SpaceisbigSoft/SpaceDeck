using System.Buffers.Binary;
using System.Text;
using SpaceDeck.Core.Model;

namespace SpaceDeck.Core.Stability;

/// <summary>A sensor kept in the crash recorder: enough to name it in a report without the catalog.</summary>
public sealed record CrashRingSensor(string Id, string Name, string Hardware, SensorKind Kind);

/// <summary>What one crash recorder file held: its sensors and the samples that were whole, oldest first.</summary>
/// <param name="Rows">Unix ms and one value per sensor (NaN = no reading).</param>
public sealed record CrashRingData(IReadOnlyList<CrashRingSensor> Sensors, IReadOnlyList<(long TimeUnixMs, float[] Values)> Rows);

/// <summary>
/// The crash recorder's file: a fixed-size ring of the last minutes of readings that survives a blue screen or a
/// power cut (the collector writes it through to the disk every couple of seconds).
/// </summary>
/// <remarks>
/// Layout: <c>"SDR1"</c>, Int32 slot count, Int32 sensor count, then per sensor its id, name and hardware name
/// (.NET BinaryWriter strings) and Int32 <see cref="SensorKind"/>; then the slots, each Int64 Unix ms, Float32 per
/// sensor, and the same Int64 again. A slot is whole only when both times match and aren't 0: a write cut off by a
/// power loss leaves them different, and the slot is skipped. Little-endian throughout.
/// </remarks>
public static class CrashRing
{
    private const string Magic = "SDR1";

    /// <summary>Most sensors a file may list (a damaged count must not allocate gigabytes).</summary>
    public const int MaxSensors = 4096;

    /// <summary>Most slots a file may have.</summary>
    public const int MaxSlots = 100_000;

    /// <summary>
    /// Kinds worth having before a crash: heat, power, voltages, clocks, loads and cooling. Throughput, data sizes,
    /// timings and the like say nothing about why a PC died and would only make the file bigger.
    /// </summary>
    public static bool IsRecorded(SensorKind kind) => kind is SensorKind.Temperature or SensorKind.Power or SensorKind.Voltage
        or SensorKind.Current or SensorKind.Clock or SensorKind.Load or SensorKind.Fan or SensorKind.Flow or SensorKind.Control;

    /// <summary>Bytes per slot for this many sensors.</summary>
    public static int SlotSize(int sensorCount) => 16 + (sensorCount * 4);

    /// <summary>The file header for these sensors and slot count.</summary>
    public static byte[] Header(IReadOnlyList<CrashRingSensor> sensors, int slots)
    {
        ArgumentNullException.ThrowIfNull(sensors);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(sensors.Count, MaxSensors);
        ArgumentOutOfRangeException.ThrowIfLessThan(slots, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(slots, MaxSlots);

        using var stream = new MemoryStream();
        using (var writer = new BinaryWriter(stream, Encoding.UTF8, leaveOpen: true))
        {
            writer.Write(Encoding.ASCII.GetBytes(Magic));
            writer.Write(slots);
            writer.Write(sensors.Count);
            foreach (var sensor in sensors)
            {
                writer.Write(sensor.Id);
                writer.Write(sensor.Name);
                writer.Write(sensor.Hardware);
                writer.Write((int)sensor.Kind);
            }
        }

        return stream.ToArray();
    }

    /// <summary>Writes one sample into a slot buffer of <see cref="SlotSize"/> bytes (NaN for a missing reading).</summary>
    public static void WriteSlot(Span<byte> slot, long timeUnixMs, ReadOnlySpan<float> values)
    {
        if (slot.Length != SlotSize(values.Length))
        {
            throw new ArgumentException("The slot doesn't fit the values.", nameof(slot));
        }

        BinaryPrimitives.WriteInt64LittleEndian(slot, timeUnixMs);
        for (var i = 0; i < values.Length; i++)
        {
            BinaryPrimitives.WriteSingleLittleEndian(slot[(8 + (i * 4))..], values[i]);
        }

        BinaryPrimitives.WriteInt64LittleEndian(slot[^8..], timeUnixMs);
    }

    /// <summary>Reads a recorder file. Torn or empty slots are skipped.</summary>
    /// <exception cref="InvalidDataException">It isn't a recorder file, or its header is damaged.</exception>
    public static CrashRingData Read(Stream stream)
    {
        ArgumentNullException.ThrowIfNull(stream);
        using var reader = new BinaryReader(stream, Encoding.UTF8, leaveOpen: true);
        var sensors = new List<CrashRingSensor>();
        int slots;
        try
        {
            if (Encoding.ASCII.GetString(reader.ReadBytes(4)) != Magic)
            {
                throw new InvalidDataException("Not a SpaceDeck crash recorder file.");
            }

            slots = reader.ReadInt32();
            var count = reader.ReadInt32();
            if (slots is < 1 or > MaxSlots || count is < 0 or > MaxSensors)
            {
                throw new InvalidDataException("Damaged crash recorder header.");
            }

            for (var i = 0; i < count; i++)
            {
                var id = reader.ReadString();
                var name = reader.ReadString();
                var hardware = reader.ReadString();
                var kind = (SensorKind)reader.ReadInt32();
                sensors.Add(new CrashRingSensor(id, name, hardware, kind));
            }
        }
        catch (Exception ex) when (ex is EndOfStreamException or FormatException)
        {
            throw new InvalidDataException("Damaged crash recorder header.", ex);
        }

        var size = SlotSize(sensors.Count);
        var slot = new byte[size];
        var rows = new List<(long TimeUnixMs, float[] Values)>();
        for (var s = 0; s < slots; s++)
        {
            if (stream.ReadAtLeast(slot, size, throwOnEndOfStream: false) < size)
            {
                break; // a file cut short: the slots that are there still count
            }

            var first = BinaryPrimitives.ReadInt64LittleEndian(slot);
            var last = BinaryPrimitives.ReadInt64LittleEndian(slot.AsSpan(size - 8));
            if (first == 0 || first != last)
            {
                continue; // never written, or a write cut off midway
            }

            var values = new float[sensors.Count];
            for (var i = 0; i < values.Length; i++)
            {
                values[i] = BinaryPrimitives.ReadSingleLittleEndian(slot.AsSpan(8 + (i * 4)));
            }

            rows.Add((first, values));
        }

        rows.Sort((a, b) => a.TimeUnixMs.CompareTo(b.TimeUnixMs));
        return new CrashRingData(sensors, rows);
    }
}
