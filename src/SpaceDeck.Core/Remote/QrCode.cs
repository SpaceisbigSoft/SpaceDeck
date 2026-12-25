using System.Text;

namespace SpaceDeck.Core.Remote;

/// <summary>
/// A QR code (ISO/IEC 18004) for a short text such as the phone page's address: byte mode, error correction M, versions
/// 1 to 3, so one block of up to 42 bytes. That is all an address needs. The PIN never belongs in one.
/// </summary>
public sealed class QrCode
{
    /// <summary>The longest text, in UTF-8 bytes.</summary>
    public const int MaxBytes = 42;

    /// <summary>The empty border a scanner needs around the code, in modules.</summary>
    public const int QuietZone = 4;

    /// <summary>Per version: the bytes for data and for error correction.</summary>
    private static readonly (int Data, int Correction)[] Versions = [(16, 10), (28, 16), (44, 26)];

    private readonly bool[] _dark;
    private readonly bool[] _fixed; // finders, timing, alignment and format: no data there, no mask

    private QrCode(int version)
    {
        Size = 17 + (4 * version);
        _dark = new bool[Size * Size];
        _fixed = new bool[Size * Size];
    }

    /// <summary>Modules per side, without the quiet zone.</summary>
    public int Size { get; }

    /// <summary>Whether a module is dark; the first is the top left one.</summary>
    public bool this[int column, int row] => _dark[(row * Size) + column];

    /// <summary>The code for <paramref name="text"/>; null when it is empty or longer than <see cref="MaxBytes"/>.</summary>
    public static QrCode? Of(string? text)
    {
        var bytes = Encoding.UTF8.GetBytes(text ?? "");
        if (bytes.Length is 0 or > MaxBytes)
        {
            return null;
        }

        var version = 1 + Array.FindIndex(Versions, v => bytes.Length <= v.Data - 2); // 2: mode, length and end
        var (dataLength, correctionLength) = Versions[version - 1];
        var data = Data(bytes, dataLength);
        var code = new QrCode(version);
        code.DrawFixed(version);
        code.DrawData([.. data, .. Correction(data, correctionLength)]);
        code.ApplyBestMask();
        return code;
    }

    /// <summary>Mode (4 bits), length (8), the text, 4 bits of end, then the padding the standard names.</summary>
    private static byte[] Data(byte[] text, int length)
    {
        var data = new byte[length];
        data[0] = (byte)(0x40 | (text.Length >> 4));
        data[1] = (byte)(text.Length << 4);
        for (var i = 0; i < text.Length; i++)
        {
            data[i + 1] |= (byte)(text[i] >> 4);
            data[i + 2] = (byte)(text[i] << 4);
        }

        for (var i = text.Length + 2; i < length; i++)
        {
            data[i] = (byte)((i - text.Length) % 2 == 0 ? 0xEC : 0x11);
        }

        return data;
    }

    /// <summary>The Reed-Solomon remainder over GF(256) with 0x11D.</summary>
    private static byte[] Correction(byte[] data, int length)
    {
        // The divisor (x − 1)(x − 2)(x − 4)…, highest power first, without its leading 1.
        var divisor = new byte[length];
        divisor[^1] = 1;
        byte root = 1;
        for (var i = 0; i < length; i++)
        {
            for (var j = 0; j < length; j++)
            {
                divisor[j] = (byte)(Multiply(divisor[j], root) ^ (j + 1 < length ? divisor[j + 1] : 0));
            }

            root = Multiply(root, 2);
        }

        var rest = new byte[length];
        foreach (var b in data)
        {
            var factor = (byte)(b ^ rest[0]);
            for (var j = 0; j < length; j++)
            {
                rest[j] = (byte)((j + 1 < length ? rest[j + 1] : 0) ^ Multiply(divisor[j], factor));
            }
        }

        return rest;
    }

    private static byte Multiply(byte a, byte b)
    {
        var product = 0;
        for (var i = 7; i >= 0; i--)
        {
            product = (product << 1) ^ ((product >> 7) * 0x11D);
            product ^= ((b >> i) & 1) * a;
        }

        return (byte)product;
    }

    private void SetFixed(int column, int row, bool dark)
    {
        _dark[(row * Size) + column] = dark;
        _fixed[(row * Size) + column] = true;
    }

    private void DrawFixed(int version)
    {
        for (var i = 0; i < Size; i++)
        {
            SetFixed(6, i, i % 2 == 0);
            SetFixed(i, 6, i % 2 == 0);
        }

        DrawSquares(3, 3, 4); // finders with their light border
        DrawSquares(Size - 4, 3, 4);
        DrawSquares(3, Size - 4, 4);
        if (version > 1)
        {
            DrawSquares(Size - 7, Size - 7, 2);
        }

        DrawFormat(0); // keeps its place free of data
    }

    /// <summary>Squares inside each other around a middle: rings 2 and 4 are light in a finder, ring 1 in the alignment mark.</summary>
    private void DrawSquares(int column, int row, int reach)
    {
        for (var dy = -reach; dy <= reach; dy++)
        {
            for (var dx = -reach; dx <= reach; dx++)
            {
                var (x, y) = (column + dx, row + dy);
                if (x >= 0 && x < Size && y >= 0 && y < Size)
                {
                    var ring = Math.Max(Math.Abs(dx), Math.Abs(dy));
                    SetFixed(x, y, reach == 4 ? ring is not (2 or 4) : ring != 1);
                }
            }
        }
    }

    /// <summary>The error correction level (M = 00) and the mask, secured by a BCH code, twice.</summary>
    private void DrawFormat(int mask)
    {
        var rest = mask;
        for (var i = 0; i < 10; i++)
        {
            rest = (rest << 1) ^ ((rest >> 9) * 0x537);
        }

        var bits = ((mask << 10) | rest) ^ 0x5412;
        bool Bit(int i) => ((bits >> i) & 1) != 0;

        for (var i = 0; i < 6; i++)
        {
            SetFixed(8, i, Bit(i));
        }

        SetFixed(8, 7, Bit(6));
        SetFixed(8, 8, Bit(7));
        SetFixed(7, 8, Bit(8));
        for (var i = 9; i < 15; i++)
        {
            SetFixed(14 - i, 8, Bit(i));
        }

        for (var i = 0; i < 8; i++)
        {
            SetFixed(Size - 1 - i, 8, Bit(i));
        }

        for (var i = 8; i < 15; i++)
        {
            SetFixed(8, Size - 15 + i, Bit(i));
        }

        SetFixed(8, Size - 8, true); // always dark
    }

    /// <summary>In columns of two from the right, up and down in turn, past the timing column.</summary>
    private void DrawData(byte[] bytes)
    {
        var next = 0;
        var isUp = true;
        for (var right = Size - 1; right >= 1; right -= 2)
        {
            if (right == 6)
            {
                right = 5;
            }

            for (var i = 0; i < Size; i++)
            {
                var row = isUp ? Size - 1 - i : i;
                for (var column = right; column >= right - 1; column--)
                {
                    if (!_fixed[(row * Size) + column] && next < bytes.Length * 8)
                    {
                        _dark[(row * Size) + column] = ((bytes[next >> 3] >> (7 - (next & 7))) & 1) != 0;
                        next++;
                    }
                }
            }

            isUp = !isUp;
        }
    }

    private void ApplyBestMask()
    {
        var best = 0;
        var least = int.MaxValue;
        for (var mask = 0; mask < 8; mask++)
        {
            ApplyMask(mask);
            DrawFormat(mask);
            if (Penalty() is var penalty && penalty < least)
            {
                (best, least) = (mask, penalty);
            }

            ApplyMask(mask); // twice is not at all
        }

        ApplyMask(best);
        DrawFormat(best);
    }

    private void ApplyMask(int mask)
    {
        for (var y = 0; y < Size; y++)
        {
            for (var x = 0; x < Size; x++)
            {
                var inverts = mask switch
                {
                    0 => (x + y) % 2 == 0,
                    1 => y % 2 == 0,
                    2 => x % 3 == 0,
                    3 => (x + y) % 3 == 0,
                    4 => ((x / 3) + (y / 2)) % 2 == 0,
                    5 => (x * y % 2) + (x * y % 3) == 0,
                    6 => ((x * y % 2) + (x * y % 3)) % 2 == 0,
                    _ => (((x + y) % 2) + (x * y % 3)) % 2 == 0,
                };
                _dark[(y * Size) + x] ^= inverts && !_fixed[(y * Size) + x];
            }
        }
    }

    /// <summary>How hard the code is to scan: long runs, 2 × 2 blocks, finder look-alikes and too much of one color.</summary>
    private int Penalty()
    {
        var penalty = 0;
        var dark = 0;
        for (var a = 0; a < Size; a++)
        {
            penalty += LinePenalty(a, isRow: true) + LinePenalty(a, isRow: false);
            for (var b = 0; b < Size; b++)
            {
                dark += this[b, a] ? 1 : 0;
                if (a > 0 && b > 0 && this[b, a] == this[b - 1, a] && this[b, a] == this[b, a - 1] && this[b, a] == this[b - 1, a - 1])
                {
                    penalty += 3;
                }
            }
        }

        return penalty + (Math.Abs((dark * 20) - (Size * Size * 10)) / (Size * Size) * 10);
    }

    private int LinePenalty(int line, bool isRow)
    {
        const int lookAlike = 0b1011101; // a finder's dark and light, beside 4 light modules
        var (penalty, run, window) = (0, 0, 0);
        for (var i = 0; i < Size; i++)
        {
            var isDark = isRow ? this[i, line] : this[line, i];
            run = i > 0 && isDark == ((window & 1) != 0) ? run + 1 : 1;
            penalty += run == 5 ? 3 : run > 5 ? 1 : 0;
            window = ((window << 1) | (isDark ? 1 : 0)) & 0x7FF;
            if (i >= 10 && window is lookAlike or (lookAlike << 4))
            {
                penalty += 40;
            }
        }

        return penalty;
    }
}
