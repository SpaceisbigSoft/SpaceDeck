using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;

namespace SpaceDeck.Core.Screens.Pixels;

/// <summary>
/// Computes a design's frame at a smaller inner size, enlarges it smoothly (Catmull-Rom) and dithers it into BGRA bytes. The
/// calling thread does the work, helped by <c>threads - 1</c> others of low priority. One frame at a time.
/// </summary>
public sealed class PixelRenderer : IDisposable
{
    private const int Lanes = 8;
    private const int Pad = 8; // room beside each inner row, so that no load runs over its ends
    private const int RowsPerPiece = 8;

    private readonly Thread[] _helpers;
    private readonly SemaphoreSlim _go = new(0);
    private readonly CountdownEvent _done = new(1);
    private readonly int[] _from; // per eight output pixels: where their inner pixels start
    private readonly int[] _index; // per output pixel: its inner pixel from there
    private readonly float[] _weights; // four per output pixel, by weight first
    private int _innerWidth;
    private int _innerHeight;
    private float[] _wide = []; // the inner rows, already as wide as the picture: R, G and B one after another
    private Action<int>? _row;
    private int _rows;
    private int _next;
    private Exception? _failure;
    private volatile bool _disposed;

    /// <param name="width">The picture's size in pixels.</param>
    public PixelRenderer(int width, int height, int threads = 1)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(width, 16);
        ArgumentOutOfRangeException.ThrowIfLessThan(height, 16);
        (Width, Height) = (width, height);
        Stride = (width + Lanes - 1) / Lanes * Lanes;
        _from = new int[Stride / Lanes];
        _index = new int[Stride];
        _weights = new float[Stride * 4];
        _helpers = new Thread[Math.Clamp(threads, 1, 16) - 1];
        for (var i = 0; i < _helpers.Length; i++)
        {
            _helpers[i] = new Thread(Help) { IsBackground = true, Priority = ThreadPriority.BelowNormal, Name = "Cooler picture " + (i + 2) };
            _helpers[i].Start();
        }
    }

    /// <summary>The inner sizes there are, by the shorter side.</summary>
    public static IReadOnlyList<int> Sizes { get; } = [480, 360, 320, 240];

    public int Width { get; }

    public int Height { get; }

    /// <summary>The picture's width rounded up to whole groups of eight.</summary>
    private int Stride { get; }

    /// <summary>Computes a frame.</summary>
    /// <param name="size">The shorter side of what is computed; more than the picture has is cut down to it.</param>
    /// <param name="bgra">Width × height × 4 bytes, the top row first, opaque.</param>
    /// <param name="brightness">Dims the finished picture: 1 = as it is.</param>
    public void Render(IPixelDesign design, PixelInputs inputs, int size, byte[] bgra, float brightness = 1) =>
        Render(design, inputs, null, 0, size, bgra, brightness);

    /// <summary>The same with a second set of inputs shining through: <paramref name="share"/> of it, 0–1.</summary>
    public void Render(IPixelDesign design, PixelInputs inputs, PixelInputs? other, float share, int size, byte[] bgra, float brightness = 1)
    {
        ArgumentNullException.ThrowIfNull(design);
        ArgumentNullException.ThrowIfNull(inputs);
        ArgumentNullException.ThrowIfNull(bgra);
        if (bgra.Length < Width * Height * 4)
        {
            throw new ArgumentException("Expected width × height × 4 bytes.", nameof(bgra));
        }

        var shorter = Math.Min(Width, Height);
        size = Math.Clamp(size, 16, shorter);
        var (innerWidth, innerHeight) = ((int)Math.Round(Width * (double)size / shorter), (int)Math.Round(Height * (double)size / shorter));
        if (innerWidth != _innerWidth || innerHeight != _innerHeight)
        {
            Prepare(innerWidth, innerHeight);
        }

        var unit = PixelInputs.Res / size;
        var frame = design.Begin(inputs with { PixelSize = unit });
        var second = other is null || share <= 0 ? null : design.Begin(other with { PixelSize = unit });
        Run(innerHeight, y => ShadeRow(frame, second, share, unit, y, brightness));
        Run(Height, y => WriteRow(y, bgra));
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        if (_helpers.Length > 0)
        {
            _go.Release(_helpers.Length);
        }

        foreach (var helper in _helpers)
        {
            helper.Join();
        }

        _go.Dispose();
        _done.Dispose();
    }

    private void Prepare(int innerWidth, int innerHeight)
    {
        (_innerWidth, _innerHeight) = (innerWidth, innerHeight);
        _wide = new float[Stride * 3 * innerHeight];
        for (var x = 0; x < Stride; x++)
        {
            var (first, weights) = Taps(Math.Min(x, Width - 1), innerWidth, Width);
            if (x % Lanes == 0)
            {
                _from[x / Lanes] = first;
            }

            _index[x] = first - _from[x / Lanes];
            for (var k = 0; k < 4; k++)
            {
                _weights[(Stride * k) + x] = weights[k];
            }
        }
    }

    /// <summary>The four inner pixels an output pixel is made of (the first may be -2) and their weights.</summary>
    private static (int First, float[] Weights) Taps(int at, int inner, int outer)
    {
        var place = ((at + 0.5) * inner / outer) - 0.5;
        var whole = (int)Math.Floor(place);
        var t = (float)(place - whole);
        return (whole - 1,
        [
            ((((-0.5f * t) + 1) * t) - 0.5f) * t,
            (((1.5f * t) - 2.5f) * t * t) + 1,
            ((((-1.5f * t) + 2) * t) + 0.5f) * t,
            ((0.5f * t) - 0.5f) * t * t,
        ]);
    }

    private void ShadeRow(IPixelFrame frame, IPixelFrame? second, float share, float unit, int row, float brightness)
    {
        var plane = Pad + ((_innerWidth + Lanes - 1) / Lanes * Lanes) + (2 * Pad);
        Span<float> line = stackalloc float[plane * 3];
        var r = line[..plane];
        var g = line.Slice(plane, plane);
        var b = line[(2 * plane)..];
        var middle = PixelInputs.Res / 2;
        F y = middle - ((row + 0.5f - (_innerHeight / 2f)) * unit);
        var lanes = Vector256.Create(0f, 1, 2, 3, 4, 5, 6, 7);
        for (var x = 0; x < _innerWidth; x += Lanes)
        {
            var at = new V2(new((lanes * unit) + Vector256.Create(middle + ((x + 0.5f - (_innerWidth / 2f)) * unit))), y);
            var colour = frame.Shade(at);
            if (second is not null)
            {
                colour = Glsl.mix(Glsl.clamp(colour, 0f, 1f), Glsl.clamp(second.Shade(at), 0f, 1f), share);
            }

            colour = Glsl.clamp(colour, 0f, 1f) * brightness; // a NaN becomes 0 here
            colour.x.V.CopyTo(r[(Pad + x)..]);
            colour.y.V.CopyTo(g[(Pad + x)..]);
            colour.z.V.CopyTo(b[(Pad + x)..]);
        }

        for (var part = 0; part < 3; part++)
        {
            var source = line.Slice(plane * part, plane);
            source[..Pad].Fill(source[Pad]);
            source[(Pad + _innerWidth)..].Fill(source[Pad + _innerWidth - 1]);
            Widen(source, _wide.AsSpan(Stride * ((row * 3) + part), Stride));
        }
    }

    private void Widen(ReadOnlySpan<float> source, Span<float> target)
    {
        ref var from = ref MemoryMarshal.GetReference(source);
        ref var weights = ref MemoryMarshal.GetArrayDataReference(_weights);
        for (var x = 0; x < Stride; x += Lanes)
        {
            var index = Vector256.Create(_index.AsSpan(x, Lanes));
            var start = Pad + _from[x / Lanes];
            var sum = Vector256<float>.Zero;
            for (var k = 0; k < 4; k++)
            {
                var near = Vector256.LoadUnsafe(ref from, (nuint)(start + k));
                sum += Vector256.ShuffleNative(near, index) * Vector256.LoadUnsafe(ref weights, (nuint)((Stride * k) + x));
            }

            sum.CopyTo(target[x..]);
        }
    }

    private void WriteRow(int row, byte[] bgra)
    {
        var (first, weights) = Taps(row, _innerHeight, Height);
        ReadOnlySpan<float> Inner(int k) => _wide.AsSpan(Stride * 3 * Math.Clamp(first + k, 0, _innerHeight - 1), Stride * 3);
        var a = Inner(0);
        var b = Inner(1);
        var c = Inner(2);
        var d = Inner(3);
        var (wa, wb, wc, wd) = (Vector256.Create(weights[0]), Vector256.Create(weights[1]), Vector256.Create(weights[2]), Vector256.Create(weights[3]));
        var pixels = MemoryMarshal.Cast<byte, int>(bgra.AsSpan(row * Width * 4, Width * 4));
        var lanes = Vector256.Create(0f, 1, 2, 3, 4, 5, 6, 7) * 0.06711056f;
        Span<int> last = stackalloc int[Lanes];
        for (var x = 0; x < Width; x += Lanes)
        {
            // Interleaved gradient noise (Jimenez): even, still, and no banding. A grain that moved would only make the JPEG larger.
            var grain = Glsl.fract(new F(lanes + Vector256.Create((x * 0.06711056f) + (row * 0.00583715f))));
            grain = Glsl.fract(grain * 52.9829189f);
            Vector256<int> Part(ReadOnlySpan<float> a, ReadOnlySpan<float> b, ReadOnlySpan<float> c, ReadOnlySpan<float> d, int at)
            {
                var v = (Vector256.Create(a.Slice(at, Lanes)) * wa) + (Vector256.Create(b.Slice(at, Lanes)) * wb)
                    + (Vector256.Create(c.Slice(at, Lanes)) * wc) + (Vector256.Create(d.Slice(at, Lanes)) * wd);
                // Black stays black: the grain grows in over the first level.
                var level = Glsl.max(new F(v * 255f), 0f);
                level = Glsl.min(level + (grain * Glsl.min(level * 4f, 1f)), 255f);
                return Vector256.ConvertToInt32Native(Vector256.Floor(level.V));
            }

            var bgr = Part(a, b, c, d, x + (2 * Stride)) | Vector256.ShiftLeft(Part(a, b, c, d, x + Stride), 8)
                | Vector256.ShiftLeft(Part(a, b, c, d, x), 16) | Vector256.Create(unchecked((int)0xFF000000));
            if (x + Lanes <= Width)
            {
                bgr.CopyTo(pixels[x..]);
            }
            else
            {
                bgr.CopyTo(last);
                last[..(Width - x)].CopyTo(pixels[x..]);
            }
        }
    }

    private void Run(int rows, Action<int> row)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        (_row, _rows, _next, _failure) = (row, rows, 0, null);
        if (_helpers.Length > 0)
        {
            _done.Reset(_helpers.Length);
            _go.Release(_helpers.Length);
        }

        Work();
        if (_helpers.Length > 0)
        {
            _done.Wait();
        }

        _row = null;
        if (_failure is { } failure)
        {
            throw new InvalidOperationException("The picture couldn't be computed.", failure);
        }
    }

    private void Work()
    {
        try
        {
            while (Interlocked.Add(ref _next, RowsPerPiece) - RowsPerPiece is var start && start < _rows)
            {
                for (var y = start; y < Math.Min(start + RowsPerPiece, _rows); y++)
                {
                    _row!(y);
                }
            }
        }
        catch (Exception e)
        {
            _failure = e;
        }
    }

    private void Help()
    {
        while (true)
        {
            _go.Wait();
            if (_disposed)
            {
                return;
            }

            Work();
            _done.Signal();
        }
    }
}
