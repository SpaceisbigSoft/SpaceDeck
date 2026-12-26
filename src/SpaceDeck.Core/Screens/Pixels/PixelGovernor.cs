namespace SpaceDeck.Core.Screens.Pixels;

/// <summary>
/// Keeps the pictures cheap beside a game: measures every frame and picks the inner size, and only when the smallest is still
/// too much, fewer frames a second. Down after half a second over the budget; up only when the larger size would
/// clearly fit for ten seconds, then to the largest that does, and longer each time that turned out wrong (a minute at most), so that
/// the picture never flickers between two sizes.
/// </summary>
public sealed class PixelGovernor
{
    /// <summary>Of one core per frame, at 30 frames a second.</summary>
    public const double DefaultBudget = 5;

    private const int Window = 15;
    private const double RoomToRise = 0.8;
    private const double FirstPatience = 10;
    private const double LongestPatience = 60;
    private const double ForgivenAfter = 120;

    private static readonly (int Size, int Fps)[] Steps = [(480, 30), (360, 30), (320, 30), (240, 30), (240, 24), (240, 20), (240, 15), (240, 12), (240, 10)];

    private readonly double[] _costs = new double[Window]; // milliseconds per million inner pixels
    private readonly double _budget;
    private readonly int _most;
    private int _count;
    private int _step = 2;
    private double _over;
    private double _fits;
    private double _patience = FirstPatience;
    private double _sinceRise = double.PositiveInfinity;
    private bool _isWarm;

    /// <param name="budget">Milliseconds of one core a frame may take, at 30 frames a second; with fewer frames each may take longer.</param>
    /// <param name="framesPerSecond">The most frames a second that are wanted.</param>
    public PixelGovernor(double budget = DefaultBudget, int framesPerSecond = 30)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(budget);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(framesPerSecond);
        _budget = budget;
        _most = framesPerSecond;
    }

    /// <summary>The inner size to compute now, by the shorter side.</summary>
    public int Size => Steps[_step].Size;

    /// <summary>The most frames a second now.</summary>
    public int FramesPerSecond => Math.Min(Steps[_step].Fps, _most);

    /// <summary>What a frame takes now, in milliseconds of one core; 0 before the first one.</summary>
    public double Milliseconds => _count == 0 ? 0 : Cost() * Size * Size / 1e6;

    /// <summary>After every frame.</summary>
    /// <param name="milliseconds">What it took, over all threads.</param>
    /// <param name="size">The size it was computed in.</param>
    /// <param name="sinceLast">Seconds from the frame before.</param>
    public void Measured(double milliseconds, int size, double sinceLast)
    {
        _costs[_count++ % Window] = milliseconds * 1e6 / ((double)size * size);
        if (_count < Window)
        {
            return;
        }

        if (!_isWarm)
        {
            // The first frames include the compiler's work: forget them, then take the right size at once.
            _isWarm = _count >= Window * 3;
            if (_isWarm)
            {
                _step = Best(1);
            }

            return;
        }

        sinceLast = Math.Clamp(sinceLast, 0, 1);
        _sinceRise += sinceLast;
        _over = Share(_step) > 1 ? _over + sinceLast : 0;
        _fits = _step > 0 && Share(_step - 1) < RoomToRise ? _fits + sinceLast : 0;
        if (_over > 0.5)
        {
            // A rise that didn't last: wait longer before the next one.
            _patience = _sinceRise < 30 ? Math.Min(_patience * 2, LongestPatience) : _patience;
            (_step, _over, _fits) = (Best(1), 0, 0);
        }
        else if (_fits > _patience)
        {
            (_step, _over, _fits, _sinceRise) = (Best(RoomToRise), 0, 0, 0); // not step by step: after a game that took minutes
        }
        else if (_sinceRise is > ForgivenAfter and < double.PositiveInfinity)
        {
            (_patience, _sinceRise) = (FirstPatience, double.PositiveInfinity);
        }
    }

    /// <summary>The largest step whose cost stays under this share of the budget.</summary>
    private int Best(double share)
    {
        for (var i = 0; i < Steps.Length; i++)
        {
            if (Share(i) <= share)
            {
                return i;
            }
        }

        return Steps.Length - 1;
    }

    private double Share(int step) => Cost() * Steps[step].Size * Steps[step].Size / 1e6 * Math.Min(Steps[step].Fps, _most) / (_budget * 30);

    /// <summary>The middle one of the last frames: a frame the game interrupted doesn't count.</summary>
    private double Cost()
    {
        Span<double> last = stackalloc double[Math.Min(_count, Window)];
        _costs.AsSpan(0, last.Length).CopyTo(last);
        last.Sort();
        return last[last.Length / 2];
    }
}
