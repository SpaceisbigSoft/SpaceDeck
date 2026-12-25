namespace SpaceDeck.Core.Screens;

/// <summary>What a GIF frame asks for once its time is over, before the next frame is drawn (GIF89a "disposal method").</summary>
public enum GifDisposal
{
    /// <summary>Not specified: left as it is.</summary>
    None = 0,

    /// <summary>Left as it is; the next frame draws on top.</summary>
    Keep = 1,

    /// <summary>The frame's rectangle is cleared to transparent (what browsers do for "restore to background").</summary>
    Background = 2,

    /// <summary>The canvas goes back to how it was before this frame was drawn.</summary>
    Previous = 3,
}

/// <summary>
/// One frame of an animation as stored: a rectangle at (<see cref="Left"/>, <see cref="Top"/>) on the canvas, its BGRA
/// pixels (alpha 0 = transparent, so the canvas shows through), how long it shows and its disposal.
/// </summary>
public sealed class AnimationFrame
{
    /// <exception cref="ArgumentException">The size is not positive or <paramref name="pixels"/> is too short.</exception>
    public AnimationFrame(int left, int top, int width, int height, byte[] pixels, TimeSpan delay, GifDisposal disposal)
    {
        ArgumentNullException.ThrowIfNull(pixels);
        if (width < 1 || height < 1 || (long)width * height * 4 > pixels.Length)
        {
            throw new ArgumentException("Expected a positive size and width × height × 4 bytes.", nameof(pixels));
        }

        Left = left;
        Top = top;
        Width = width;
        Height = height;
        Pixels = pixels;
        Delay = delay < TimeSpan.Zero ? TimeSpan.Zero : delay;
        Disposal = disposal;
    }

    public int Left { get; }

    public int Top { get; }

    public int Width { get; }

    public int Height { get; }

    public byte[] Pixels { get; }

    public TimeSpan Delay { get; }

    public GifDisposal Disposal { get; }
}

/// <summary>
/// A decoded picture or animation: the canvas size and its frames, in order. A still picture is one full-size frame. The
/// frames are kept as stored (optimized GIFs keep only what changed), so memory stays small; <see cref="GifComposer"/>
/// draws them in turn.
/// </summary>
public sealed class AnimationClip
{
    /// <exception cref="ArgumentException">No frames, or a size that is not positive.</exception>
    public AnimationClip(int width, int height, IReadOnlyList<AnimationFrame> frames)
    {
        ArgumentNullException.ThrowIfNull(frames);
        if (width < 1 || height < 1 || frames.Count == 0)
        {
            throw new ArgumentException("Expected a positive size and at least one frame.", nameof(frames));
        }

        Width = width;
        Height = height;
        Frames = frames;
        Duration = TimeSpan.FromTicks(frames.Sum(f => f.Delay.Ticks));
    }

    public int Width { get; }

    public int Height { get; }

    public IReadOnlyList<AnimationFrame> Frames { get; }

    /// <summary>One pass through every frame.</summary>
    public TimeSpan Duration { get; }

    /// <summary>More than one frame, with time to show them.</summary>
    public bool IsAnimated => Frames.Count > 1 && Duration > TimeSpan.Zero;

    /// <summary>What its pixels take in memory.</summary>
    public long PixelBytes => Frames.Sum(f => (long)f.Pixels.Length);

    /// <summary>A still picture as a clip of one frame.</summary>
    public static AnimationClip Still(BgraImage image)
    {
        ArgumentNullException.ThrowIfNull(image);
        return new AnimationClip(image.Width, image.Height, [new AnimationFrame(0, 0, image.Width, image.Height, image.Pixels, TimeSpan.Zero, GifDisposal.None)]);
    }
}

/// <summary>
/// Draws an animation's frames onto a canvas the way browsers do, so optimized GIFs (frames that only hold what
/// changed, with transparent holes and disposal methods) come out whole. Forward only; going back starts over from
/// the first frame. Not thread-safe: one composer per player.
/// </summary>
/// <remarks>
/// Works a row at a time on the part of a frame that lies on the canvas, copying runs of opaque pixels in one go: this
/// runs for every frame of every GIF showing (UI thread and player thread), on canvases up to 2048 × 2048.
/// </remarks>
public sealed class GifComposer
{
    private readonly AnimationClip _clip;

    /// <summary>
    /// The canvas under the frame being drawn, for a "restore to previous" frame: only that frame's rectangle, because
    /// drawing it changes nothing else. Kept between frames and grown when a larger one needs it.
    /// </summary>
    private byte[] _saved = [];

    private bool _hasSaved;

    public GifComposer(AnimationClip clip)
    {
        ArgumentNullException.ThrowIfNull(clip);
        _clip = clip;
        Canvas = new BgraImage(clip.Width, clip.Height);
    }

    /// <summary>The composed picture (straight alpha; transparent where no frame has drawn).</summary>
    public BgraImage Canvas { get; }

    /// <summary>The frame last drawn; -1 before the first.</summary>
    public int Index { get; private set; } = -1;

    /// <summary>Composes up to frame <paramref name="index"/> (clamped to the frames there are).</summary>
    public void MoveTo(int index)
    {
        index = Math.Clamp(index, 0, _clip.Frames.Count - 1);
        if (index < Index)
        {
            Reset();
        }

        while (Index < index)
        {
            Step();
        }
    }

    /// <summary>Back to an empty canvas, before the first frame.</summary>
    public void Reset()
    {
        Array.Clear(Canvas.Pixels);
        _hasSaved = false;
        Index = -1;
    }

    private void Step()
    {
        if (Index >= 0)
        {
            ApplyDisposal(_clip.Frames[Index]);
        }

        Index++;
        var frame = _clip.Frames[Index];
        if (frame.Disposal == GifDisposal.Previous)
        {
            Save(frame);
        }

        Draw(frame);
    }

    private void ApplyDisposal(AnimationFrame frame)
    {
        switch (frame.Disposal)
        {
            case GifDisposal.Background:
                Clear(frame);
                break;
            case GifDisposal.Previous when _hasSaved:
                Restore(frame);
                _hasSaved = false;
                break;
        }
    }

    /// <summary>Opaque pixels replace the canvas; transparent ones (alpha 0) leave it showing.</summary>
    private void Draw(AnimationFrame frame)
    {
        if (!TryClip(frame, out var area))
        {
            return;
        }

        var canvas = Canvas.Pixels.AsSpan();
        var source = frame.Pixels.AsSpan();
        for (var y = area.Top; y < area.Bottom; y++)
        {
            var canvasRow = canvas.Slice(CanvasOffset(area.Left, y), area.RowBytes);
            var sourceRow = source.Slice(FrameOffset(frame, area.Left, y), area.RowBytes);
            var x = 0;
            while (x < area.RowBytes)
            {
                while (x < area.RowBytes && sourceRow[x + 3] == 0)
                {
                    x += 4;
                }

                var start = x;
                while (x < area.RowBytes && sourceRow[x + 3] != 0)
                {
                    x += 4;
                }

                if (x > start)
                {
                    sourceRow[start..x].CopyTo(canvasRow[start..]);
                }
            }
        }
    }

    /// <summary>The frame's rectangle goes back to transparent.</summary>
    private void Clear(AnimationFrame frame)
    {
        if (!TryClip(frame, out var area))
        {
            return;
        }

        var canvas = Canvas.Pixels.AsSpan();
        for (var y = area.Top; y < area.Bottom; y++)
        {
            canvas.Slice(CanvasOffset(area.Left, y), area.RowBytes).Clear();
        }
    }

    /// <summary>Keeps the canvas under the frame's rectangle in <see cref="_saved"/>, row after row.</summary>
    private void Save(AnimationFrame frame)
    {
        _hasSaved = true;
        if (!TryClip(frame, out var area))
        {
            return;
        }

        var size = area.RowBytes * (area.Bottom - area.Top);
        if (_saved.Length < size)
        {
            _saved = new byte[size];
        }

        var canvas = Canvas.Pixels.AsSpan();
        var saved = _saved.AsSpan();
        for (var y = area.Top; y < area.Bottom; y++)
        {
            canvas.Slice(CanvasOffset(area.Left, y), area.RowBytes).CopyTo(saved.Slice((y - area.Top) * area.RowBytes));
        }
    }

    /// <summary>Puts back what <see cref="Save"/> kept for the same frame.</summary>
    private void Restore(AnimationFrame frame)
    {
        if (!TryClip(frame, out var area))
        {
            return;
        }

        var canvas = Canvas.Pixels.AsSpan();
        var saved = _saved.AsSpan();
        for (var y = area.Top; y < area.Bottom; y++)
        {
            saved.Slice((y - area.Top) * area.RowBytes, area.RowBytes).CopyTo(canvas.Slice(CanvasOffset(area.Left, y)));
        }
    }

    /// <summary>The part of the frame that lies on the canvas, in canvas pixels; false when none does.</summary>
    private bool TryClip(AnimationFrame frame, out ClipArea area)
    {
        var left = Math.Max(0, frame.Left);
        var top = Math.Max(0, frame.Top);
        var right = (int)Math.Min(Canvas.Width, (long)frame.Left + frame.Width);
        var bottom = (int)Math.Min(Canvas.Height, (long)frame.Top + frame.Height);
        area = new ClipArea(left, top, bottom, (right - left) * 4);
        return right > left && bottom > top;
    }

    private int CanvasOffset(int x, int y) => (y * Canvas.Stride) + (x * 4);

    private static int FrameOffset(AnimationFrame frame, int x, int y) => (((y - frame.Top) * frame.Width) + (x - frame.Left)) * 4;

    /// <summary>Columns <see cref="Left"/> on (<see cref="RowBytes"/> bytes a row) of rows <see cref="Top"/> to <see cref="Bottom"/> (exclusive).</summary>
    private readonly record struct ClipArea(int Left, int Top, int Bottom, int RowBytes);
}

/// <summary>Which frame of a looping animation shows when.</summary>
public static class AnimationTimeline
{
    /// <summary>Shortest frame time a GIF may ask for; shorter ones (and 0) play at <see cref="ShortDelayReplacement"/>.</summary>
    public static readonly TimeSpan MinimumDelay = TimeSpan.FromMilliseconds(20);

    /// <summary>What browsers use for a GIF frame delay under 20 ms (most of those were made for 10 fps).</summary>
    public static readonly TimeSpan ShortDelayReplacement = TimeSpan.FromMilliseconds(100);

    /// <summary>A video further behind than this goes on from where it is instead of racing after the clock.</summary>
    public static readonly TimeSpan LongestLag = TimeSpan.FromSeconds(1);

    /// <summary>
    /// How far to move a video's clock on: after the PC slept, or a stall, its next frame was due long ago. Zero for a small lag,
    /// which is caught up.
    /// </summary>
    public static TimeSpan LagToSkip(TimeSpan now, TimeSpan due) => now - due > LongestLag ? now - due : TimeSpan.Zero;

    /// <summary>
    /// How many decoded clips to drop from a cache, the least recently used first, so that it keeps to both limits. The newest
    /// one always stays: something shows it.
    /// </summary>
    /// <param name="bytes">Each clip's size, the least recently used first; 0 while it is being decoded.</param>
    public static int ClipsToDrop(IReadOnlyList<long> bytes, int mostClips, long mostBytes)
    {
        ArgumentNullException.ThrowIfNull(bytes);
        var (dropped, sum) = (0, bytes.Sum());
        while (dropped < bytes.Count - 1 && (bytes.Count - dropped > mostClips || sum > mostBytes))
        {
            sum -= bytes[dropped++];
        }

        return dropped;
    }

    /// <summary>A GIF frame delay, given in hundredths of a second, as a time: under 20 ms becomes 100 ms.</summary>
    public static TimeSpan GifDelay(int hundredths)
    {
        var delay = TimeSpan.FromMilliseconds(Math.Max(0, hundredths) * 10.0);
        return delay < MinimumDelay ? ShortDelayReplacement : delay;
    }

    /// <summary>
    /// The frame showing at <paramref name="time"/> since the animation started (looping forever), how many loops
    /// came before it, and when the next frame is due (in the same time; null for a still picture).
    /// </summary>
    public static (int Index, long Loop, TimeSpan? NextChange) At(AnimationClip clip, TimeSpan time)
    {
        ArgumentNullException.ThrowIfNull(clip);
        if (!clip.IsAnimated)
        {
            return (0, 0, null);
        }

        if (time < TimeSpan.Zero)
        {
            time = TimeSpan.Zero;
        }

        var loop = time.Ticks / clip.Duration.Ticks;
        var loopStart = loop * clip.Duration.Ticks;
        var into = time.Ticks - loopStart;
        var end = 0L;
        for (var i = 0; i < clip.Frames.Count; i++)
        {
            end += clip.Frames[i].Delay.Ticks;
            if (into < end)
            {
                return (i, loop, TimeSpan.FromTicks(loopStart + end));
            }
        }

        return (clip.Frames.Count - 1, loop, TimeSpan.FromTicks(loopStart + clip.Duration.Ticks)); // not reached: into < Duration
    }
}
