using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using SpaceDeck.App.Controls;
using SpaceDeck.App.Services.Media;
using SpaceDeck.Core.Screens;
using SpaceDeck.Core.Screens.Art;
using SpaceDeck.Core.Screens.Pixels;

namespace SpaceDeck.App.Services;

/// <summary>Everything one run of a moving display needs; a different value means a new player. Readings and colours come with <see cref="PumpDisplayPlayer.Show"/>.</summary>
internal sealed record PumpDisplayPlayback(string DesignId, ScreenMotion Motion, int Rotation, int Quality, int Width, int Height, PixelGrowth GrowsWith = PixelGrowth.LoadAndTemperature);

/// <summary>What a frame said, for the status line.</summary>
/// <param name="Picture">Upright and frozen; null when nobody looks at it.</param>
/// <param name="IsAtRest">A growing display without the reading it grows with: it stands still, though other readings go on.</param>
internal sealed record PumpDisplayFrame(BitmapSource? Picture, int Bytes, double FramesPerSecond, bool IsStopped, bool IsAtRest = false);

/// <summary>
/// Moves a ready-made display (<see cref="ArtAnimator"/>, or <see cref="PixelBitmap"/> for a growing one) on one cooler screen: draws, encodes and sends every frame on its own
/// thread, so neither it nor the app makes the other stutter. The UI thread only hands over the newest readings. Frames keep to
/// the same pace and budget as a GIF (<see cref="FramePacer"/>, <see cref="ScreenFrameBudget"/>). When the readings stop, it
/// comes to rest and sends nothing more, so the collector turns the screen black.
/// </summary>
internal sealed class PumpDisplayPlayer
{
    private static readonly TimeSpan KeepAlive = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan ReportEvery = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan LogEvery = TimeSpan.FromMinutes(1);

    /// <summary>A growing display goes on by this much at most, so that it grows softly again after standing still.</summary>
    private static readonly TimeSpan LongestStep = TimeSpan.FromMilliseconds(250);

    private readonly PumpDisplayDesign _design;
    private readonly Func<byte[], CancellationToken, Task> _send;
    private readonly Dispatcher _dispatcher;
    private readonly Action<PumpDisplayFrame> _onFrame;
    private readonly Action<string, Exception?> _onProblem;
    private readonly CancellationTokenSource _stop = new();
    private readonly AutoResetEvent _changed = new(false);
    private readonly Thread _thread;
    private Input _input;
    private int _stopped;
    private int _waitingReports;
    private byte[]? _copy;

    /// <param name="send">Sends one JPEG (any thread); the token ends the wait for its turn once the player is stopped.</param>
    /// <param name="onFrame">On the UI thread; for every frame while <see cref="IsWatched"/>, else once a second.</param>
    /// <param name="onProblem">On the UI thread; with an exception the player has ended.</param>
    public PumpDisplayPlayer(PumpDisplayPlayback playback, ArtModel model, bool isStopped, IReadOnlyDictionary<string, string>? colours, Func<byte[], CancellationToken, Task> send,
        Dispatcher dispatcher, Action<PumpDisplayFrame> onFrame, Action<string, Exception?> onProblem)
    {
        Playback = playback;
        _design = PumpDisplays.Find(playback.DesignId);
        _send = send;
        _dispatcher = dispatcher;
        _onFrame = onFrame;
        _onProblem = onProblem;
        _input = new(model, new ArtPalette(_design.Colours, colours), isStopped, 1);
        _thread = new Thread(Run) { IsBackground = true, Name = "SpaceDeck cooler display" };
        _thread.SetApartmentState(ApartmentState.STA);
    }

    public PumpDisplayPlayback Playback { get; }

    /// <summary>Somebody sees the preview: it gets every frame. Any thread.</summary>
    public bool IsWatched { get; set; }

    public void Start() => _thread.Start();

    /// <summary>The newest readings and colours. UI thread.</summary>
    /// <param name="isStopped">All readings stopped: one last picture that says so, then nothing.</param>
    public void Show(ArtModel model, bool isStopped, IReadOnlyDictionary<string, string>? colours)
    {
        var input = _input;
        var palette = new ArtPalette(_design.Colours, colours);
        if (_design.Colours.All(c => palette[c.Id] == input.Palette[c.Id]))
        {
            palette = input.Palette; // another object means other colours: that wakes a display that stands still
        }

        if (Playback.Motion == ScreenMotion.Off && isStopped == input.IsStopped && Looks(model) == Looks(input.Model) && palette == input.Palette)
        {
            return; // nothing one could see
        }

        Volatile.Write(ref _input, new(model, palette, isStopped, input.Version + 1));
        _changed.Set();
    }

    /// <summary>Ends it: nothing more is reported, and nothing more sent once the thread sees it.</summary>
    /// <param name="wait">For the end of the app: until it has, or half a second.</param>
    public void Stop(bool wait)
    {
        if (Interlocked.Exchange(ref _stopped, 1) != 0)
        {
            return;
        }

        _stop.Cancel();
        _changed.Set();
        if (wait && _thread.IsAlive)
        {
            _thread.Join(TimeSpan.FromMilliseconds(500));
        }
    }

    /// <summary>The part of a model that can be seen in a still picture, without the slow history.</summary>
    private static string Looks(ArtModel m) => string.Join('|', new object?[]
    {
        m.Main, m.CpuLoad, m.CpuClock, m.CpuPower, m.GpuLoad, m.GpuClock, m.GpuPower, m.VideoMemory, m.Memory, m.Fans, m.FullTime, m.Date, m.Notice, m.Alert,
    }.Concat(m.Readings.Others));

    private void Run()
    {
        var token = _stop.Token;
        var isSmooth = Playback.Motion != ScreenMotion.Off;
        using var resolution = isSmooth ? TimerResolution.Begin() : null;
        try
        {
            var framesPerSecond = Playback.Motion switch { ScreenMotion.Smooth => CoolerScreenSettings.MaxFps, _ => 10 };
            var pacer = new FramePacer(framesPerSecond, KeepAlive);
            var picker = new JpegQualityPicker(Playback.Quality, ScreenFrameBudget.ForAnimation(framesPerSecond));
            var meter = new FrameRateMeter();
            var cost = new FrameCost();
            var room = new FrameRoom(framesPerSecond);
            var animator = new ArtAnimator();
            var visual = new DrawingVisual();
            var bitmap = new RenderTargetBitmap(Playback.Width, Playback.Height, 96, 96, PixelFormats.Pbgra32);
            var (upWidth, upHeight) = ScreenGeometry.DrawSize(Playback.Width, Playback.Height, Playback.Rotation);
            using var growing = _design.Pixel is { } pixel ? new PixelBitmap(pixel, upWidth, upHeight) : null;
            var clock = Stopwatch.StartNew();
            var (lastReport, lastLog, lastPump) = (-ReportEvery, TimeSpan.Zero, TimeSpan.Zero);
            var (frame, sent, isDone) = (0L, -1L, false);
            var (grown, lastDrawn) = (TimeSpan.Zero, TimeSpan.Zero);
            ArtPalette? drawnPalette = null; // of the last frame that went out

            // The reading it grows with is missing while others go on: the next frame would be the same picture.
            bool IsResting(Input now) => isSmooth && !now.IsStopped && growing is { IsAtRest: true } && now.Palette == drawnPalette
                && PixelTarget.Of(now.Model, Playback.GrowsWith) is { HasReadings: false, Mark: PumpDisplayState.Normal };

            WaitHandle[] wakes = [_changed, token.WaitHandle];
            while (!token.IsCancellationRequested)
            {
                var input = Volatile.Read(ref _input);
                var isStopped = input.IsStopped;
                isDone &= isStopped && input.Palette == drawnPalette;
                var version = !isSmooth ? input.Version : IsResting(input) ? sent : frame;
                if (!isDone && pacer.ShouldSend(clock.Elapsed, version))
                {
                    frame++;
                    sent = version;
                    var started = clock.Elapsed;
                    BitmapSource shown = bitmap;
                    if (growing is not null)
                    {
                        // It smooths the readings itself, and says how many frames a second this PC has room for.
                        grown += started - lastDrawn < LongestStep ? started - lastDrawn : LongestStep;
                        lastDrawn = started;
                        shown = isSmooth ? growing.Next(input.Model, Playback.GrowsWith, input.Palette, grown.TotalSeconds, Playback.Rotation)
                            : growing.Still(input.Model, Playback.GrowsWith, input.Palette, Playback.Rotation);
                    }
                    else
                    {
                        Draw(visual, bitmap, isSmooth ? animator.Next(input.Model, started.TotalSeconds) : input.Model, input.Palette);
                    }

                    var drawn = clock.Elapsed;
                    var jpeg = CoolerScreenRenderer.EncodeJpeg(shown, picker);
                    cost.Add(drawn - started, clock.Elapsed - drawn, jpeg?.Length ?? 0);
                    if (isSmooth && Math.Min(room.After(clock.Elapsed - started), growing?.FramesPerSecond ?? framesPerSecond) is var most && most != pacer.MaxFramesPerSecond)
                    {
                        pacer = new FramePacer(most, KeepAlive);
                        pacer.ShouldSend(started, version); // this one
                    }

                    if (jpeg is null)
                    {
                        Post(() => _onProblem("This display doesn't fit in a 256 KiB picture: choose a lower quality.", null));
                    }
                    else if (!token.IsCancellationRequested && TrySend(jpeg, token))
                    {
                        drawnPalette = input.Palette;
                        isDone = isStopped && (!isSmooth || (growing?.IsAtRest ?? animator.IsAtRest));
                        var now = clock.Elapsed;
                        meter.Add(now);
                        if (now - lastReport >= ReportEvery || isDone || (IsWatched && Volatile.Read(ref _waitingReports) == 0))
                        {
                            lastReport = now;
                            var report = new PumpDisplayFrame(Upright(shown), jpeg.Length, meter.FramesPerSecond(now), isStopped, IsResting(input));
                            Interlocked.Increment(ref _waitingReports);
                            Post(() =>
                            {
                                Interlocked.Decrement(ref _waitingReports);
                                _onFrame(report);
                            });
                        }
                    }
                }

                var time = clock.Elapsed;
                if (time - lastLog >= LogEvery)
                {
                    lastLog = time;
                    cost.Log(growing is null ? _design.Id : $"{_design.Id} ({growing.Cost})");
                }

                if (time - lastPump >= TimeSpan.FromSeconds(1))
                {
                    // WPF tidies up after its drawings through this thread's dispatcher, which nobody else runs here.
                    lastPump = time;
                    Dispatcher.CurrentDispatcher.Invoke(static () => { }, DispatcherPriority.ApplicationIdle);
                }

                var latest = Volatile.Read(ref _input);
                var isMoving = isSmooth && !isDone && !IsResting(latest);
                var wait = isDone ? KeepAlive
                    : pacer.NextCheck(time, !isSmooth ? latest.Version : isMoving ? frame : sent, isMoving ? time : null) - clock.Elapsed;
                if (wait > TimeSpan.Zero)
                {
                    // Moving, new readings can wait for the next frame; still, they are what there is to draw.
                    _ = isMoving ? token.WaitHandle.WaitOne(wait) : WaitHandle.WaitAny(wakes, wait) >= 0;
                }
            }
        }
        catch (Exception ex)
        {
            if (!token.IsCancellationRequested)
            {
                Post(() => _onProblem($"Couldn't draw the screen: {ex.Message}", ex));
            }
        }
        finally
        {
            Dispatcher.FromThread(Thread.CurrentThread)?.InvokeShutdown();
        }
    }

    /// <summary>Turned as the cooler needs it: one bitmap for all frames, drawn anew.</summary>
    private void Draw(DrawingVisual visual, RenderTargetBitmap bitmap, ArtModel model, ArtPalette palette)
    {
        var (width, height) = ScreenGeometry.DrawSize(Playback.Width, Playback.Height, Playback.Rotation);
        using (var dc = visual.RenderOpen())
        {
            var turn = Matrix.Identity;
            turn.RotateAt(Playback.Rotation, width / 2d, height / 2d);
            turn.Translate((Playback.Width - width) / 2d, (Playback.Height - height) / 2d);
            var turned = new MatrixTransform(turn);
            turned.Freeze();
            dc.PushTransform(turned);
            _design.Paint(dc, new Size(width, height), model, palette, 1);
            dc.Pop();
        }

        bitmap.Clear();
        bitmap.Render(visual);
    }

    /// <summary>A copy for the app's window: the bitmap itself is drawn over for the next frame.</summary>
    private BitmapSource Upright(BitmapSource bitmap)
    {
        if (bitmap.IsFrozen)
        {
            return CoolerScreenRenderer.Rotate(bitmap, 360 - Playback.Rotation); // a growing display's: its own for every frame
        }

        var stride = bitmap.PixelWidth * 4;
        var pixels = _copy ??= new byte[stride * bitmap.PixelHeight]; // kept: almost a megabyte, 30 times a second
        bitmap.CopyPixels(pixels, stride, 0);
        var copy = BitmapSource.Create(bitmap.PixelWidth, bitmap.PixelHeight, 96, 96, PixelFormats.Bgr32, null, pixels, stride);
        copy.Freeze();
        return CoolerScreenRenderer.Rotate(copy, 360 - Playback.Rotation);
    }

    private bool TrySend(byte[] jpeg, CancellationToken token)
    {
        try
        {
            _send(jpeg, token).GetAwaiter().GetResult();
            return true;
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or ObjectDisposedException or OperationCanceledException)
        {
            Post(() => _onProblem("Waiting for the collector…", null));
            return false;
        }
    }

    private void Post(Action report) => _dispatcher.BeginInvoke(DispatcherPriority.Background, () =>
    {
        if (Volatile.Read(ref _stopped) == 0)
        {
            report();
        }
    });

    private sealed record Input(ArtModel Model, ArtPalette Palette, bool IsStopped, long Version);

    /// <summary>
    /// Fewer frames a second where drawing and encoding would keep a whole core busy: at most three quarters of its time.
    /// </summary>
    private sealed class FrameRoom(int most)
    {
        private const int Window = 30;

        private readonly int[] _rates = [.. new[] { 30, 24, 20, 15, 12, 10, 8, 5 }.Where(r => r <= most)];

        private double _sum;
        private int _count;
        private int _rate = most;
        private bool _isWarm;

        /// <summary>The frames a second there is room for, looked at every 30 frames; the first ones include the compiler's work.</summary>
        public int After(TimeSpan frame)
        {
            _sum += frame.TotalSeconds;
            if (++_count < Window)
            {
                return _rate;
            }

            var each = _sum / Window;
            (_sum, _count) = (0, 0);
            if (_isWarm)
            {
                // Back up only with room to spare, so that it doesn't go to and fro.
                _rate = _rates.FirstOrDefault(r => r * each <= (r > _rate ? 0.6 : 0.75), _rates[^1]);
            }

            _isWarm = true;
            return _rate;
        }
    }

    /// <summary>What a minute of frames cost, for the log.</summary>
    private sealed class FrameCost
    {
        private int _frames;
        private TimeSpan _draw;
        private TimeSpan _encode;
        private TimeSpan _worst;
        private long _bytes;

        public void Add(TimeSpan draw, TimeSpan encode, int bytes)
        {
            _frames++;
            _draw += draw;
            _encode += encode;
            _bytes += bytes;
            _worst = draw + encode > _worst ? draw + encode : _worst;
        }

        public void Log(string design)
        {
            if (_frames > 0)
            {
                LogFiles.Append(Path.Combine(AppSettings.Directory, "cooler-screen.log"), string.Create(CultureInfo.InvariantCulture,
                    $"{DateTime.Now:yyyy-MM-dd HH:mm:ss}  {design}: {_frames} frames in a minute, draw {_draw.TotalMilliseconds / _frames:0.0} ms, encode {_encode.TotalMilliseconds / _frames:0.0} ms, longest {_worst.TotalMilliseconds:0} ms, {_bytes / 1024d / _frames:0} KB each{Environment.NewLine}"),
                    256 * 1024);
            }

            (_frames, _draw, _encode, _worst, _bytes) = (0, default, default, default, 0);
        }
    }
}
