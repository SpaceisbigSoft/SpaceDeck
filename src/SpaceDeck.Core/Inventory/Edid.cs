using System.Globalization;
using System.Text;

namespace SpaceDeck.Core.Inventory;

/// <summary>A monitor as its EDID describes it (no serial number).</summary>
/// <param name="Maker">The three-letter PNP maker code, e.g. "AUS" for ASUS.</param>
/// <param name="ProductCode">The maker's product code as four hex digits.</param>
/// <param name="Name">The model name the monitor reports, when it has one.</param>
public sealed record MonitorIdentity(string Maker, string ProductCode, string? Name);

/// <summary>Reads a monitor's maker, product code and name from its EDID block.</summary>
public static class Edid
{
    private static readonly byte[] Header = [0x00, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0x00];
    private const byte NameTag = 0xFC;

    /// <summary>The monitor's identity, or null when <paramref name="edid"/> isn't a valid EDID base block.</summary>
    public static MonitorIdentity? Parse(ReadOnlySpan<byte> edid)
    {
        if (edid.Length < 128 || !edid[..8].SequenceEqual(Header))
        {
            return null;
        }

        // Bytes 8–9: three 5-bit letters, big-endian ('A' = 1). Bytes 10–11: product code, little-endian.
        var packed = (edid[8] << 8) | edid[9];
        Span<char> letters = stackalloc char[3];
        for (var i = 0; i < 3; i++)
        {
            var value = (packed >> (10 - (5 * i))) & 0x1F;
            if (value is < 1 or > 26)
            {
                return null;
            }

            letters[i] = (char)('A' + value - 1);
        }

        var product = edid[10] | (edid[11] << 8);

        // Four 18-byte descriptors from byte 54; a display descriptor starts 00 00 00 <tag> 00, then 13 bytes of text.
        string? name = null;
        for (var offset = 54; offset <= 108; offset += 18)
        {
            var d = edid.Slice(offset, 18);
            if (d[0] == 0 && d[1] == 0 && d[2] == 0 && d[3] == NameTag)
            {
                name = Text(d[5..]);
                break;
            }
        }

        return new MonitorIdentity(new string(letters), product.ToString("X4", CultureInfo.InvariantCulture), name);
    }

    private static string? Text(ReadOnlySpan<byte> bytes)
    {
        var end = bytes.IndexOfAny((byte)0x0A, (byte)0x00); // LF ends it; some monitors pad with NUL instead
        var text = Encoding.ASCII.GetString(end >= 0 ? bytes[..end] : bytes).Trim();
        return text.Length == 0 || text.Any(c => c < 0x20 || c > 0x7E) ? null : text;
    }
}
