using System.Diagnostics;
using SpaceDeck.Core.Screens.Art;

namespace SpaceDeck.Core.Screens.Pixels;

/// <summary>
/// One growing display as it runs on a cooler or in a preview: takes the newest readings, smooths them, computes the next
/// frame at the size the budget allows and turns it. One thread at a time.
/// </summary>
public sealed class PixelPicture : IDisposable
{
    private readonly IPixelDesign _design;
    private readonly PixelRenderer _renderer;
    private readonly PixelDrive _drive = new();
    private readonly PixelGovernor _governor;
    private readonly byte[] _upright;
    private readonly byte[] _turned;
    private PixelPalette? _palette;
    private double _last = double.NaN;
    private PumpDisplayState _mark = PumpDisplayState.Normal;

    /// <param name="width">Of the upright picture.</param>
    /// <param name="threads">The calling thread and so many more less one.</param>
    /// <param name="budget">Milliseconds of one core per frame, see <see cref="PixelGovernor"/>.</param>
    /// <param name="framesPerSecond">The most frames a second that are wanted: with fewer, each may be finer.</param>
    public PixelPicture(IPixelDesign design, int width, int height, int threads = 1, double budget = PixelGovernor.DefaultBudget, int framesPerSecond = 30)
    {
        ArgumentNullException.ThrowIfNull(design);
        _design = design;
        _renderer = new PixelRenderer(width, height, threads);
        _governor = new PixelGovernor(budget, framesPerSecond);
        _upright = new byte[width * height * 4];
        _turned = new byte[width * height * 4];
    }

    /// <summary>How many frames a second it can do within its budget: 30, or fewer on a slow or busy PC.</summary>
    public int FramesPerSecond => _governor.FramesPerSecond;

    /// <summary>The inner size of the last frames.</summary>
    public int Size => _governor.Size;

    /// <summary>What a frame takes, in milliseconds of one core.</summary>
    public double Milliseconds => _governor.Milliseconds;

    /// <summary>Without readings it has come to a stop: the next frame would be the same, as long as its sign is (<see cref="Mark"/>).</summary>
    public bool IsAtRest => _drive.IsAtRest;

    /// <summary>The sign on the last frame.</summary>
    public PumpDisplayState Mark => _mark;

    /// <summary>The next frame.</summary>
    /// <param name="now">Seconds on any clock that runs evenly.</param>
    /// <param name="rotation">0, 90, 180 or 270 degrees clockwise.</param>
    /// <returns>BGRA, the top row first; width and height change places at 90 and 270. Written over by the next frame.</returns>
    public byte[] Next(PixelTarget target, ArtPalette colours, double now, int rotation = 0)
    {
        var seconds = double.IsNaN(_last) ? 0 : now - _last;
        _last = now;
        _drive.Advance(seconds, target);
        _mark = target.Mark;
        return Compute(colours, _governor.Size, rotation, seconds);
    }

    /// <summary>A single picture of what the readings say, without any movement.</summary>
    /// <param name="size">Its inner size; a small picture needs no more than its own.</param>
    public byte[] Still(PixelTarget target, ArtPalette colours, int size = 480, int rotation = 0)
    {
        _drive.Settle(target);
        _mark = target.Mark;
        return Compute(colours, size, rotation, null);
    }

    public void Dispose() => _renderer.Dispose();

    private byte[] Compute(ArtPalette colours, int size, int rotation, double? seconds)
    {
        if (_palette?.Colours != colours)
        {
            _palette = new PixelPalette(colours);
        }

        var start = Stopwatch.GetTimestamp();
        _renderer.Render(_design, _drive.Inputs(_palette), _drive.Other(_palette), _drive.OtherShare, size, _upright, _drive.Brightness);
        if (seconds is { } since && _drive.OtherShare == 0)
        {
            _governor.Measured(Stopwatch.GetElapsedTime(start).TotalMilliseconds, Math.Min(size, Math.Min(_renderer.Width, _renderer.Height)), since);
        }

        PixelMark.Draw(_upright, _renderer.Width, _renderer.Height, _mark);
        if (rotation == 0)
        {
            return _upright;
        }

        Turn(_upright, _renderer.Width, _renderer.Height, rotation, _turned);
        return _turned;
    }

    /// <summary>A picture of four bytes a pixel turned clockwise.</summary>
    internal static void Turn(ReadOnlySpan<byte> picture, int width, int height, int rotation, Span<byte> turned)
    {
        var from = System.Runtime.InteropServices.MemoryMarshal.Cast<byte, int>(picture);
        var to = System.Runtime.InteropServices.MemoryMarshal.Cast<byte, int>(turned);
        for (var y = 0; y < height; y++)
        {
            var row = from.Slice(y * width, width);
            var (start, step) = rotation switch
            {
                90 => (height - 1 - y, height),
                180 => ((width * height) - 1 - (y * width), -1),
                270 => (((width - 1) * height) + y, -height),
                _ => (y * width, 1),
            };
            foreach (var pixel in row)
            {
                to[start] = pixel;
                start += step;
            }
        }
    }
}
