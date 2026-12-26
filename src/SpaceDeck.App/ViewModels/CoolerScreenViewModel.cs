using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SpaceDeck.App.Controls;
using SpaceDeck.App.Services;
using SpaceDeck.App.Services.Media;
using SpaceDeck.Core.Screens;
using SpaceDeck.Core.Screens.Art;
using SpaceDeck.Core.Screens.Pixels;

namespace SpaceDeck.App.ViewModels;

/// <summary>
/// One cooler screen in Settings → Cooler screen, and what feeds it while it is on (and the collector takes frames):
/// <list type="bullet">
/// <item>a dashboard: drawn on the UI thread every 1–5 s, or at up to the max frames a second while it has an animated
/// GIF; encoded off the UI thread;</item>
/// <item>a ready-made display (<see cref="PumpDisplays"/>): drawn and moved by a <see cref="PumpDisplayPlayer"/>
/// on its own thread, which gets the readings from here;</item>
/// <item>a picture, GIF, video or slideshow: a <see cref="ScreenMediaPlayer"/> on its own thread draws, encodes and
/// sends at the content's own rate up to the max frames a second (a still picture every 5 s).</item>
/// </list>
/// Each frame is drawn fresh and sent once; when it stops, nothing more is sent. UI thread.
/// </summary>
public sealed partial class CoolerScreenViewModel : ObservableObject, IDisposable, IScreenPlayerHost
{
    /// <summary>Beside everything that moves on the cooler.</summary>
    private const string MotionWarning = "Experimental: with moving pictures this cooler’s USB connection can hang after some hours. The coolant reading and the screen then stop until you use “Restart cooler USB”. In every hang so far the pump kept running; check its speed.";

    private static readonly TimeSpan KeepAlive = TimeSpan.FromSeconds(5);

    private readonly CoolerScreenService _service;
    private readonly CoolerScreenSettings _settings;
    private readonly DispatcherTimer _timer;
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly FrameRateMeter _meter = new();
    private CoolerScreenRenderer? _renderer;

    /// <summary>Dashboard frames' JPEG quality within their budget; used by one encode at a time (<c>_busy</c>).</summary>
    private JpegQualityPicker? _qualityPicker;
    private ScreenMediaPlayer? _player;
    private PumpDisplayPlayer? _displayPlayer;
    private DispatcherTimer? _colourChange;
    private DispatcherTimer? _retry;
    private bool _isColourAsked;
    private readonly RetryPause _retryPause = new();
    private FramePacer? _pacer;

    /// <summary>For a dashboard with a GIF: how many frames a second its drawing leaves room for, and the setting that was made for.</summary>
    private FrameRoom? _room;
    private int _roomFor;
    private IDisposable? _timerResolution;
    private readonly StoppedScreen _stopped = new();
    private ScreenTarget _target;
    private TimeSpan _lastModeCheck;
    private long _frameNumber;
    private bool _busy;
    private bool _isRedrawAsked;
    private bool _redrawAfterSend;

    /// <summary>Cancelled when drawing stops: a frame still waiting for its turn to be sent then never is.</summary>
    private CancellationTokenSource _drawing = new();
    private bool _disposed;
    private bool _creatingDashboard;
    private bool _importing;
    private string? _lastError;

    /// <summary>The last frame drawn (what the cooler shows, upright), for the small preview.</summary>
    [ObservableProperty]
    private BitmapSource? _preview;

    [ObservableProperty]
    private string _status = "Off";

    /// <summary>Nothing is sent now: the picture below is what the cooler showed last, not what it shows.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PictureNote), nameof(PictureTitle))]
    private bool _isPictureOld;

    internal CoolerScreenViewModel(CoolerScreenService service, CoolerScreenSettings settings, ScreenTarget target)
    {
        _service = service;
        _settings = settings;
        _target = target;
        _timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(settings.IntervalSeconds) };
        _timer.Tick += (_, _) => OnTick();
    }

    public string HardwareId => _target.HardwareId;

    /// <summary>The last picture that really went to the cooler; null while none has since the start. The new look shows this one, never one only drawn.</summary>
    internal SentFrame? LastSent { get; private set; }

    public BitmapSource? SentPicture => LastSent?.Picture;

    /// <summary>"Last sent 6:13 PM" over a picture that isn't the cooler's any more, else null.</summary>
    public string? PictureNote => IsPictureOld && LastSent is { } last ? $"Last sent {Appearance.Unbroken(Appearance.When(last.At))}" : null;

    /// <summary>Over the large preview beside the displays.</summary>
    public string PictureTitle => IsPictureOld || LastSent is null ? "Your cooler" : "Your cooler now";

    /// <param name="isLast">No other follows: the readings stopped, or this screen was stopped meanwhile.</param>
    internal void ShowSent(BitmapSource picture, bool isLast)
    {
        var (note, title) = (PictureNote, PictureTitle);
        LastSent = new(picture, DateTime.Now);
        IsPictureOld = isLast;
        OnPropertyChanged(nameof(SentPicture));

        // Up to 30 pictures a second: the words are only news when they change.
        if (PictureNote != note)
        {
            OnPropertyChanged(nameof(PictureNote));
        }

        if (PictureTitle != title)
        {
            OnPropertyChanged(nameof(PictureTitle));
        }
    }

    /// <summary>The screen was away for a while and is back: what was sent before still was.</summary>
    internal void TakeOver(SentFrame earlier)
    {
        LastSent = earlier;
        IsPictureOld = true;
    }

    /// <summary>"Lian Li GA II LCD · 480 × 480".</summary>
    public string Title => string.Create(CultureInfo.CurrentCulture, $"{_target.Name} · {_target.Width} × {_target.Height}");

    internal ScreenTarget Target
    {
        get => _target;
        set
        {
            if (value == _target)
            {
                return;
            }

            _target = value;
            OnPropertyChanged(nameof(Title));
        }
    }

    /// <summary>On: draw and send. Turning it on the first time makes the "Cooler screen" dashboard.</summary>
    public bool Enabled
    {
        get => _settings.Enabled;
        set
        {
            if (value == _settings.Enabled)
            {
                return;
            }

            _settings.Enabled = value;
            if (value && _settings.Content == ScreenContentMode.Dashboard)
            {
                EnsureDashboard();
            }

            _service.Save();
            OnPropertyChanged();
            UpdateRunning();
            _service.UpdateScreenUse();
        }
    }

    // ---- What it shows ----------------------------------------------------------------------------------------------

    public IReadOnlyList<Option<ScreenContentMode>> ContentModes { get; } =
    [
        new("A dashboard", ScreenContentMode.Dashboard),
        new("A ready-made display", ScreenContentMode.Display),
        new("A picture", ScreenContentMode.Picture),
        new("An animated GIF or a video (experimental)", ScreenContentMode.Animation),
        new("A slideshow of a folder", ScreenContentMode.Slideshow),
    ];

    public Option<ScreenContentMode>? ContentMode
    {
        get => ContentModes.FirstOrDefault(o => o.Value == _settings.Content);
        set
        {
            if (value is null || value.Value == _settings.Content)
            {
                return;
            }

            StopDrawing(); // the new one starts with a frame at once
            _settings.Content = value.Value;
            ShowChosenGroup();
            _retryPause.Reset();
            if (_settings.Enabled && value.Value == ScreenContentMode.Dashboard)
            {
                EnsureDashboard();
            }

            _service.Save();
            OnPropertyChanged();
            OnPropertyChanged(nameof(IsDashboardMode));
            OnPropertyChanged(nameof(IsDisplayMode));
            OnPropertyChanged(nameof(IsDrawnLive));
            OnPropertyChanged(nameof(IsMovingDisplay));
            OnPropertyChanged(nameof(IsGrowingDisplay));
            OnPropertyChanged(nameof(UsesInterval));
            OnPropertyChanged(nameof(IsFileMode));
            OnPropertyChanged(nameof(IsSlideshowMode));
            OnPropertyChanged(nameof(IsMediaMode));
            OnPropertyChanged(nameof(FileHint));
            UpdateRunning();
            _service.UpdateScreenUse();
        }
    }

    public bool IsDashboardMode => _settings.Content == ScreenContentMode.Dashboard;

    public bool IsDisplayMode => _settings.Content == ScreenContentMode.Display;

    /// <summary>A dashboard or a ready-made display: drawn from the readings, at the chosen interval.</summary>
    public bool IsDrawnLive => IsDashboardMode || IsDisplayMode;

    /// <summary>A picture or an animation: one file.</summary>
    public bool IsFileMode => _settings.Content is ScreenContentMode.Picture or ScreenContentMode.Animation;

    public bool IsSlideshowMode => _settings.Content == ScreenContentMode.Slideshow;

    /// <summary>A file or a folder: fit and background colour apply.</summary>
    public bool IsMediaMode => !IsDrawnLive;

    /// <summary>The ready-made displays with this screen's colours, by group.</summary>
    public IReadOnlyList<PumpDisplayChoice> Displays => _displays ??= [.. PumpDisplays.All.Select(d => new PumpDisplayChoice(d, _settings.ColoursOf(d.Id)))];

    private IReadOnlyList<PumpDisplayChoice>? _displays;

    /// <summary>The ready-made display chosen.</summary>
    public PumpDisplayChoice? Display
    {
        get => Displays.First(d => d.Design == PumpDisplays.Find(_settings.DisplayId));
        set
        {
            if (value is null || value.Id == _settings.DisplayId)
            {
                return;
            }

            StopDrawing(); // the new one starts with a frame at once
            _settings.DisplayId = value.Id;
            _retryPause.Reset();
            _service.Save();
            OnPropertyChanged();
            ShowChosenGroup();
            OnPropertyChanged(nameof(ShownDisplay));
            OnPropertyChanged(nameof(Colours));
            OnPropertyChanged(nameof(IsMovingDisplay));
            OnPropertyChanged(nameof(IsGrowingDisplay));
            OnPropertyChanged(nameof(UsesInterval));
            UpdateRunning();
        }
    }

    /// <summary>The groups the displays stand in, in their order (<see cref="PumpDisplayUses"/>).</summary>
    public IReadOnlyList<string> DisplayGroups => _displayGroups ??= [.. Displays.Select(d => d.Group).Distinct()];

    private IReadOnlyList<string>? _displayGroups;

    /// <summary>The group looked at. Only the settings page changes with it: the display chosen stays, and nothing is sent or saved.</summary>
    public string? DisplayGroup
    {
        get => _displayGroup ??= Display!.Group;
        set
        {
            if (value is null || value == DisplayGroup || !DisplayGroups.Contains(value))
            {
                return;
            }

            _displayGroup = value;
            _shownDisplays = null;
            OnPropertyChanged();
            OnPropertyChanged(nameof(IsWordlessGroup));
            OnPropertyChanged(nameof(ShownDisplays));
            OnPropertyChanged(nameof(ShownDisplay)); // after the list, which let go of the one it had
        }
    }

    private string? _displayGroup;

    /// <summary>The displays of <see cref="DisplayGroup"/>.</summary>
    public IReadOnlyList<PumpDisplayChoice> ShownDisplays => _shownDisplays ??= [.. Displays.Where(d => d.Group == DisplayGroup)];

    private IReadOnlyList<PumpDisplayChoice>? _shownDisplays;

    /// <summary>The display chosen, while its group is the one looked at. A list whose entries change says null, which chooses nothing.</summary>
    public PumpDisplayChoice? ShownDisplay
    {
        get => Display is { } chosen && chosen.Group == DisplayGroup ? chosen : null;
        set => Display = value;
    }

    public bool IsWordlessGroup => DisplayGroup == PumpDisplayDesign.GrowingGroup;

    /// <summary>The page opens on the group of the display chosen.</summary>
    internal void ShowChosenGroup() => DisplayGroup = Display!.Group;

    /// <summary>The colours of the display chosen, to change them.</summary>
    public PumpColoursViewModel Colours
    {
        get
        {
            var choice = Display!;
            if (_colours?.Choice != choice)
            {
                _colours = new PumpColoursViewModel(choice, OnColourChanged) { Moves = _settings.Motion != ScreenMotion.Off, GrowsWith = _settings.GrowsWith };
            }

            return _colours;
        }
    }

    private PumpColoursViewModel? _colours;

    /// <summary>The display chosen moves: it has a motion setting.</summary>
    public bool IsMovingDisplay => IsDisplayMode && Display!.Design.IsMoving;

    /// <summary>The update interval counts: not for a display that moves, which takes the readings every second.</summary>
    public bool UsesInterval => IsDrawnLive && !IsMovingDisplay;

    /// <summary>The most frames a second count: for a file that moves, a slideshow with GIFs, or a dashboard with one.</summary>
    public bool UsesFrameRate => _settings.Content is ScreenContentMode.Animation or ScreenContentMode.Slideshow || (IsDashboardMode && Dashboard?.HasAnimation == true);

    /// <summary>The same places need the warning about moving pictures; a ready-made display has it at its motion setting.</summary>
    public bool ShowsMotionWarning => UsesFrameRate;

    public string MotionNote => IsMovingDisplay ? "Every display can move. " + MotionWarning : MotionWarning;

    public IReadOnlyList<Option<ScreenMotion>> Motions { get; } =
    [
        new("Off", ScreenMotion.Off), new("Light, 10 frames a second", ScreenMotion.Light),
        new("Smooth, 30 frames a second", ScreenMotion.Smooth),
    ];

    public Option<ScreenMotion>? Motion
    {
        get => Motions.FirstOrDefault(o => o.Value == _settings.Motion);
        set
        {
            if (value is null || value.Value == _settings.Motion)
            {
                return;
            }

            _settings.Motion = value.Value;
            _colours?.Moves = value.Value != ScreenMotion.Off;
            _service.Save();
            OnPropertyChanged();
            UpdateRunning();
        }
    }

    /// <summary>The display chosen has no text and grows with a reading: it can be chosen which.</summary>
    public bool IsGrowingDisplay => IsDisplayMode && Display!.Design.IsGrowing;

    public IReadOnlyList<Option<PixelGrowth>> Growths { get; } =
    [
        new("Load and temperature", PixelGrowth.LoadAndTemperature), new("CPU load", PixelGrowth.CpuLoad), new("GPU load", PixelGrowth.GpuLoad),
        new("CPU temperature", PixelGrowth.CpuTemperature), new("GPU temperature", PixelGrowth.GpuTemperature),
    ];

    public Option<PixelGrowth>? GrowsWith
    {
        get => Growths.FirstOrDefault(o => o.Value == _settings.GrowsWith);
        set
        {
            if (value is null || value.Value == _settings.GrowsWith)
            {
                return;
            }

            _settings.GrowsWith = value.Value;
            _colours?.GrowsWith = value.Value;
            _service.Save();
            OnPropertyChanged();
            UpdateRunning();
        }
    }

    /// <summary>The preview is on the screen: it then moves as the cooler does. Off when Windows' animations are off.</summary>
    internal bool IsPreviewWatched
    {
        get;
        set
        {
            field = value;
            _displayPlayer?.IsWatched = value;
        }
    }

    /// <summary>Shown at once; stored when the slider has come to a stop, not at every step of it.</summary>
    private void OnColourChanged(string colourId, string? hex)
    {
        _settings.SetColour(Display!.Id, colourId, hex);
        if (!_isColourAsked)
        {
            _isColourAsked = true; // "Shift all colors" changes every one of them at each step
            _timer.Dispatcher.BeginInvoke(DispatcherPriority.Background, () =>
            {
                _isColourAsked = false;
                FeedDisplay();
            });
        }

        if (_colourChange is null)
        {
            _colourChange = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(600) };
            _colourChange.Tick += (_, _) => SaveColours();
        }

        _colourChange.Stop();
        _colourChange.Start();
    }

    private void SaveColours()
    {
        if (_colourChange is { IsEnabled: true } waiting)
        {
            waiting.Stop();
            _service.Save();
        }
    }

    /// <summary>The chosen file's name, or what to do.</summary>
    public string FileText => _settings.MediaName ?? (_settings.MediaPath is { } path ? Path.GetFileName(path) : "No file chosen");

    public string FileHint => _settings.Content == ScreenContentMode.Animation
        ? "GIFs play at their own speed; videos (MP4, MOV, WMV, AVI…) play whatever Windows plays, without sound. Both loop."
        : "PNG, JPEG, BMP, TIFF or GIF.";

    public string FolderText => _settings.SlideshowFolder ?? "No folder chosen";

    public System.Collections.ObjectModel.ObservableCollection<DashboardDocumentViewModel> Dashboards => _service.Dashboards;

    public DashboardDocumentViewModel? Dashboard
    {
        get => _service.FindDashboard(_settings.DashboardId);
        set
        {
            if (value is null || value.Id == _settings.DashboardId)
            {
                return;
            }

            if (Dashboard is { } old)
            {
                old.ScreenPreview = null;
            }

            _settings.DashboardId = value.Id;
            _retryPause.Reset();
            _service.Save();
            OnPropertyChanged();
            UpdateRunning();
            Redraw(); // not one interval later
            _service.UpdateScreenUse();
        }
    }

    public IReadOnlyList<Option<int>> Intervals { get; } =
    [
        .. Enumerable.Range(CoolerScreenSettings.MinIntervalSeconds, CoolerScreenSettings.MaxIntervalSeconds - CoolerScreenSettings.MinIntervalSeconds + 1)
            .Select(s => new Option<int>(s == 1 ? "Every second" : $"Every {s} seconds", s)),
    ];

    public Option<int>? Interval
    {
        get => Intervals.FirstOrDefault(o => o.Value == _settings.IntervalSeconds);
        set
        {
            if (value is null || value.Value == _settings.IntervalSeconds)
            {
                return;
            }

            _settings.IntervalSeconds = value.Value;
            _service.Save();
            if (_pacer is null && _displayPlayer is null)
            {
                _timer.Interval = TimeSpan.FromSeconds(value.Value);
            }

            OnPropertyChanged();
            UpdateRunning();
        }
    }

    public IReadOnlyList<Option<int>> SlideDurations { get; } =
        [new("5 seconds", 5), new("10 seconds", 10), new("15 seconds", 15), new("30 seconds", 30), new("1 minute", 60), new("5 minutes", 300)];

    public Option<int>? SlideDuration
    {
        get => SlideDurations.FirstOrDefault(o => o.Value == _settings.SlideSeconds);
        set
        {
            if (value is null || value.Value == _settings.SlideSeconds)
            {
                return;
            }

            _settings.SlideSeconds = value.Value;
            _service.Save();
            OnPropertyChanged();
            UpdateRunning();
        }
    }

    public IReadOnlyList<Option<ImageFit>> Fits { get; } =
        [new("Fill the screen (crop the edges)", ImageFit.Fill), new("Fit inside (bars in the background color)", ImageFit.Fit)];

    public Option<ImageFit>? Fit
    {
        get => Fits.FirstOrDefault(o => o.Value == _settings.Fit);
        set
        {
            if (value is null || value.Value == _settings.Fit)
            {
                return;
            }

            _settings.Fit = value.Value;
            _service.Save();
            OnPropertyChanged();
            UpdateRunning();
        }
    }

    public IReadOnlyList<Option<string>> Backgrounds { get; } =
        [new("Black", "#000000"), new("Dark gray", "#202020"), new("Dark blue", "#0B1730"), new("White", "#FFFFFF")];

    public Option<string>? Background
    {
        get => Backgrounds.FirstOrDefault(o => string.Equals(o.Value, _settings.Background, StringComparison.OrdinalIgnoreCase));
        set
        {
            if (value is null || string.Equals(value.Value, _settings.Background, StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            _settings.Background = value.Value;
            _service.Save();
            OnPropertyChanged();
            UpdateRunning();
        }
    }

    public IReadOnlyList<Option<int>> FrameRates { get; } =
    [
        .. new[] { 1, 2, 5, 10, 12, 15, 20, 24, 25, 30 }
            .Select(f => new Option<int>(f == CoolerScreenSettings.DefaultFps ? $"{f} (default)" : $"{f}", f)),
    ];

    /// <summary>Most frames a second for animations, videos and dashboards with a GIF (1–30).</summary>
    public Option<int>? MaxFrameRate
    {
        get => FrameRates.FirstOrDefault(o => o.Value == _settings.MaxFramesPerSecond);
        set
        {
            if (value is null || value.Value == _settings.MaxFramesPerSecond)
            {
                return;
            }

            _settings.MaxFramesPerSecond = value.Value;
            _service.Save();
            OnPropertyChanged();
            UpdateRunning();
        }
    }

    public IReadOnlyList<Option<int>> Rotations { get; } =
        [new("Upright", 0), new("90° clockwise", 90), new("Upside down", 180), new("90° counter-clockwise", 270)];

    public Option<int>? Rotation
    {
        get => Rotations.FirstOrDefault(o => o.Value == _settings.Rotation);
        set
        {
            if (value is null || value.Value == _settings.Rotation)
            {
                return;
            }

            _settings.Rotation = value.Value;
            _service.Save();
            OnPropertyChanged();
            UpdateRunning();
        }
    }

    public IReadOnlyList<Option<int>> Qualities { get; } =
    [
        .. new[] { 50, 60, 70, 80, 85, 90, 95, 100 }.Select(q => new Option<int>(q == CoolerScreenSettings.DefaultQuality ? $"{q} (default)" : $"{q}", q)),
    ];

    public Option<int>? Quality
    {
        get => Qualities.FirstOrDefault(o => o.Value == _settings.JpegQuality);
        set
        {
            if (value is null || value.Value == _settings.JpegQuality)
            {
                return;
            }

            _settings.JpegQuality = value.Value;
            _service.Save();
            OnPropertyChanged();
            UpdateRunning();
        }
    }

    // ---- Starting and stopping --------------------------------------------------------------------------------------

    /// <summary>Starts or stops the loop for the current settings and collector state, and says why in <see cref="Status"/>.</summary>
    internal void UpdateRunning()
    {
        if (_disposed)
        {
            return;
        }

        OnPropertyChanged(nameof(UsesFrameRate));
        OnPropertyChanged(nameof(ShowsMotionWarning));
        OnPropertyChanged(nameof(MotionNote));
        if (!_settings.Enabled)
        {
            Stop("Off");
            Preview = null;
            return;
        }

        if (_service.Blocked is { } blocked)
        {
            Stop(blocked);
            return;
        }

        if (_settings.Content == ScreenContentMode.Dashboard)
        {
            StopPlayer();
            RunDashboard();
        }
        else if (IsDisplayMode)
        {
            StopPlayer();
            RunDisplay();
        }
        else
        {
            StopDrawing();
            RunMedia();
        }
    }

    internal void OnDashboardsChanged()
    {
        OnPropertyChanged(nameof(Dashboard));
        UpdateRunning();
    }

    /// <summary>
    /// WPF tells windows about a changed skin, but not the renderer's offscreen <see cref="System.Windows.Interop.HwndSource"/>:
    /// it would keep the old background under the new text. So a new one is made. Also after the last frame without readings.
    /// </summary>
    internal void OnSkinChanged()
    {
        if (_renderer is not null)
        {
            _renderer.Dispose();
            _renderer = null;
            _stopped.Sent(false);
            Redraw();
        }
    }

    /// <summary>Draws the dashboard or still display soon, once every tile has heard of what changed.</summary>
    private void Redraw()
    {
        if (!_isRedrawAsked)
        {
            _isRedrawAsked = true;
            _timer.Dispatcher.BeginInvoke(DispatcherPriority.Background, () =>
            {
                _isRedrawAsked = false;
                _redrawAfterSend = _busy; // the frame on its way still has the old look
                if (_timer.IsEnabled && _displayPlayer is null)
                {
                    _ = SendFrameAsync();
                }
            });
        }
    }

    /// <summary>The readings stopped or are back: draw that now, not one interval later (a frame on its way draws it next).</summary>
    internal void OnReadingsStoppedOrBack()
    {
        if (_displayPlayer is not null)
        {
            FeedDisplay();
        }
        else if (_timer.IsEnabled)
        {
            Redraw(); // not at once: the tiles hear of it after this, and would still say "Waiting" or "No reading"
        }
    }

    /// <summary>True while this screen is on and shows <paramref name="dashboard"/>.</summary>
    internal bool ShowsDashboard(DashboardDocumentViewModel dashboard) =>
        _settings.Enabled && _settings.Content == ScreenContentMode.Dashboard && _settings.DashboardId == dashboard.Id;

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _retry?.Stop();
        SaveColours();
        _displayPlayer?.Stop(wait: true);
        StopDrawing();
        StopPlayer(wait: true);
    }

    private bool CanRun => !_disposed && _settings.Enabled && _service.CanSend;

    private void Stop(string status)
    {
        StopDrawing();
        StopPlayer();
        Status = status;
        IsPictureOld = true;
    }

    private void StopDrawing()
    {
        _stopped.Sent(false); // turned on again without readings, it says so once more
        _timer.Stop();
        _drawing.Cancel();
        _drawing = new();
        _displayPlayer?.Stop(wait: false);
        _displayPlayer = null;
        _pacer = null;
        _timerResolution?.Dispose();
        _timerResolution = null;

        // The offscreen window is only kept while frames are being drawn.
        if (_renderer is not null)
        {
            _renderer.Dispose();
            _renderer = null;
            if (Dashboard is { } dashboard)
            {
                dashboard.ScreenPreview = null; // the square editor's preview isn't live any more
            }
        }
    }

    /// <summary>Stops the player; only <paramref name="wait"/> (closing) waits for its thread to end.</summary>
    private void StopPlayer(bool wait = false)
    {
        var player = _player;
        _player = null; // reports from it are ignored from now on
        player?.Stop(wait);
    }

    // ---- A dashboard or a ready-made display --------------------------------------------------------------------------------

    private void RunDashboard()
    {
        // Made here only while none was ever chosen (no sensors yet when it was turned on). A deleted one isn't made
        // again behind the user's back: turning the screen off and on, or choosing another, does that.
        if (_settings.DashboardId is null)
        {
            EnsureDashboard();
        }

        if (Dashboard is not { } dashboard)
        {
            Stop(_settings.DashboardId is null ? "Waiting for sensors…" : "Its dashboard wasn't found: choose another.");
            return;
        }

        if (dashboard.HasAnimation)
        {
            // A GIF on it: drawn as often as the pacer allows, on a fine timer.
            if (_pacer is null || _roomFor != _settings.MaxFramesPerSecond)
            {
                _roomFor = _settings.MaxFramesPerSecond;
                _pacer = new FramePacer(_roomFor, KeepAlive);
                _room = new FrameRoom(_pacer.MaxFramesPerSecond);
            }

            _timerResolution ??= TimerResolution.Begin();
            _timer.Interval = _pacer.MinInterval;
        }
        else
        {
            UseInterval();
        }

        StartDrawing();
    }

    private void RunDisplay()
    {
        if (_service.DisplayModel(_target) is not { } model)
        {
            Stop("Waiting for sensors…");
            return;
        }

        if (Display!.Design is { IsMoving: true } design)
        {
            RunMovingDisplay(design, model);
            return;
        }

        UseInterval();
        StartDrawing();
    }

    /// <summary>A new player whenever something changed that isn't a reading or a colour; the timer only hands it the readings.</summary>
    private void RunMovingDisplay(PumpDisplayDesign design, ArtModel model)
    {
        var playback = new PumpDisplayPlayback(design.Id, _settings.Motion, _settings.Rotation, _settings.JpegQuality, _target.Width, _target.Height, design.IsGrowing ? _settings.GrowsWith : default);
        if (_displayPlayer?.Playback == playback)
        {
            return;
        }

        StopDrawing();
        Status = "Starting…";
        var hardwareId = _target.HardwareId;
        _displayPlayer = new PumpDisplayPlayer(playback, model, Notice() is not null, _settings.ColoursOf(design.Id), (jpeg, stop) => _service.SendAsync(hardwareId, jpeg, stop), _timer.Dispatcher,
            OnDisplayFrame, OnDisplayProblem) { IsWatched = IsPreviewWatched };
        _displayPlayer.Start();
        _timer.Interval = TimeSpan.FromSeconds(1);
        _timer.Start();
    }

    /// <summary>The newest readings and colours for the display that moves; nothing for the others.</summary>
    private void FeedDisplay()
    {
        if (_displayPlayer is { } player && _service.DisplayModel(_target) is { } model)
        {
            player.Show(model, Notice() is not null, _settings.ColoursOf(player.Playback.DesignId));
        }
    }

    private void OnDisplayFrame(PumpDisplayFrame frame)
    {
        var isBack = IsPictureOld;
        Preview = frame.Picture;
        ShowSent(frame.Picture, frame.IsStopped);

        var status = frame.IsStopped && Notice() is { } notice ? StoppedText(notice) : DisplayStatus(frame);
        if (_clock.Elapsed - _lastStatus >= TimeSpan.FromSeconds(1) || frame.IsStopped || isBack)
        {
            _lastStatus = _clock.Elapsed; // the picture moves, the words need not flicker
            Status = status;
        }
    }

    private TimeSpan _lastStatus;

    /// <summary>Of a display that moves: its rate isn't known after the first frame, and one that stands still has none.</summary>
    private string DisplayStatus(PumpDisplayFrame frame) =>
        frame.IsAtRest ? StatusText(frame.Bytes, StillPicture)
        : _settings.Motion != ScreenMotion.Off && frame.FramesPerSecond < 1 ? "Starting…"
        : StatusText(frame.Bytes, frame.FramesPerSecond);

    private void OnDisplayProblem(string status, Exception? error)
    {
        if (error is null)
        {
            Status = status;
            IsPictureOld = true; // it goes on trying, but this one wasn't sent
            return;
        }

        Fail(status, error);
    }

    /// <summary>
    /// Stops, and tries again after a while: Windows may have failed for a moment (waking up, a new graphics driver), and the cooler must
    /// not stay dark until a setting changes.
    /// </summary>
    private void Fail(string status, Exception error)
    {
        Stop(status);
        LogOnce(error);
        if (_retry is null)
        {
            _retry = new DispatcherTimer(DispatcherPriority.Background);
            _retry.Tick += (_, _) =>
            {
                _retry.Stop();
                if (_player is null && _displayPlayer is null && !_timer.IsEnabled)
                {
                    UpdateRunning();
                }
            };
        }

        _retry.Interval = _retryPause.AfterFailure(_clock.Elapsed);
        _retry.Start();
    }

    private static string StoppedText(string notice) => $"{notice}. The cooler's screen turns black until they are back.";

    private void UseInterval()
    {
        _pacer = null;
        _timerResolution?.Dispose();
        _timerResolution = null;
        _timer.Interval = TimeSpan.FromSeconds(_settings.IntervalSeconds);
    }

    private void StartDrawing()
    {
        if (!_timer.IsEnabled)
        {
            _meter.Clear();
            _timer.Start();
            Status = "Starting…";
            _ = SendFrameAsync(); // the first frame now, not one interval later
        }
    }

    private void OnTick()
    {
        if (_displayPlayer is not null)
        {
            FeedDisplay();
            return;
        }

        // A GIF added to the dashboard or taken off it switches between the two paces (checked once a second at most).
        var now = _clock.Elapsed;
        if (now - _lastModeCheck >= TimeSpan.FromSeconds(1) || _pacer is null)
        {
            _lastModeCheck = now;
            if (IsDashboardMode && Dashboard is { } dashboard && dashboard.HasAnimation != (_pacer is not null))
            {
                UpdateRunning();
                return;
            }
        }

        if (_pacer is { } pacer)
        {
            // Drawn when a GIF on it shows another frame, and every few seconds for the readings (as without a GIF).
            var version = _renderer is { } renderer ? ContentVersion(renderer, now) : ++_frameNumber; // nothing drawn yet
            if (!_busy && pacer.ShouldSend(now, version))
            {
                _ = SendFrameAsync();
            }

            WaitForNextFrame();
            return;
        }

        _ = SendFrameAsync();
    }

    private TimeSpan Refresh => TimeSpan.FromSeconds(_settings.IntervalSeconds);

    private long ContentVersion(CoolerScreenRenderer renderer, TimeSpan now) => FramePacer.ContentVersion(renderer.FramesShown, now, Refresh);

    /// <summary>
    /// With a GIF on the dashboard the timer next looks when a frame may be due, not every few milliseconds. Asked again whenever a
    /// GIF shows its next frame, and when a frame has gone out.
    /// </summary>
    private void WaitForNextFrame()
    {
        if (_pacer is not { } pacer || _busy || !_timer.IsEnabled)
        {
            return;
        }

        var now = _clock.Elapsed;
        var wait = _renderer is { } renderer ? pacer.NextCheck(now, ContentVersion(renderer, now), FramePacer.NextRefresh(now, Refresh)) - now : pacer.MinInterval;
        _timer.Interval = wait > TimeSpan.FromMilliseconds(1) ? wait : TimeSpan.FromMilliseconds(1);
    }

    private CoolerScreenRenderer NewRenderer()
    {
        var renderer = new CoolerScreenRenderer();
        renderer.FrameShown += WaitForNextFrame;
        return renderer;
    }

    /// <summary>Turned on without a dashboard (the first time, or after its dashboard was deleted): it gets the built-in one.</summary>
    private void EnsureDashboard()
    {
        // Adding the dashboard raises the dashboard list's change, which comes back here before the id is stored.
        if (_creatingDashboard || Dashboard is not null)
        {
            return;
        }

        _creatingDashboard = true;
        try
        {
            if (_service.CreateDefaultDashboard(_target) is { } created)
            {
                _settings.DashboardId = created.Id;
                _service.Save();
                OnPropertyChanged(nameof(Dashboard));
            }
        }
        finally
        {
            _creatingDashboard = false;
        }
    }

    /// <summary>
    /// Draws (UI thread), turns and encodes (off it) and sends one frame of the dashboard or ready-made display. A tick that comes while the
    /// last frame is still on its way is skipped, so frames never queue up.
    /// </summary>
    private async Task SendFrameAsync()
    {
        if (_busy || !CanRun || !IsDrawnLive)
        {
            return;
        }

        // One of the two: the dashboard, or what the ready-made display says.
        var content = _settings.Content;
        var design = _settings.DisplayId;
        var dashboard = IsDashboardMode ? Dashboard : null;
        var display = IsDisplayMode ? _service.DisplayModel(_target) : null;
        if (dashboard is null && display is null)
        {
            return;
        }

        var notice = Notice();
        if (!_stopped.ShouldDraw(notice is not null))
        {
            return;
        }

        _busy = true;
        var stopped = _drawing.Token;
        var sentBefore = LastSent;
        try
        {
            var rotation = _settings.Rotation;
            var (drawWidth, drawHeight) = ScreenGeometry.DrawSize(_target.Width, _target.Height, rotation);
            BitmapSource upright;
            var started = _clock.Elapsed;
            if (dashboard is not null)
            {
                upright = (_renderer ??= NewRenderer()).Render(dashboard, drawWidth, drawHeight, notice);
                dashboard.ScreenPreview = upright;
            }
            else
            {
                upright = CoolerScreenRenderer.RenderDisplay(design, display!, drawWidth, drawHeight);
            }

            Preview = upright;
            var (pacer, version) = (_pacer, _renderer is { } drawnBy ? ContentVersion(drawnBy, started) : 0);

            // A dashboard with a GIF on it (paced) shares the animation budget; a plain one is sent every few seconds.
            var budget = _pacer is not null ? ScreenFrameBudget.ForAnimation(_settings.MaxFramesPerSecond) : ScreenFrameRules.MaxJpegBytes;
            var picker = _qualityPicker ??= new JpegQualityPicker(_settings.JpegQuality, budget);
            picker.Configure(_settings.JpegQuality, budget);
            var drawing = _clock.Elapsed - started;
            var (jpeg, encoding) = await Task.Run(() =>
            {
                var begun = Stopwatch.GetTimestamp();
                var encoded = CoolerScreenRenderer.EncodeJpeg(CoolerScreenRenderer.Rotate(upright, rotation), picker);
                return (encoded, Stopwatch.GetElapsedTime(begun));
            });
            if (pacer is not null && pacer == _pacer && _room!.After(drawing + encoding) is var most && most != pacer.MaxFramesPerSecond)
            {
                _pacer = new FramePacer(most, KeepAlive);
                _pacer.ShouldSend(started, version); // this one, not what a GIF has shown since
            }

            // Turned off, switched to something else, or the collector went away while encoding: that frame is never sent.
            if (stopped.IsCancellationRequested || !CanRun || _settings.Content != content || (display is not null && _settings.DisplayId != design)
                || (dashboard is not null && _settings.DashboardId != dashboard.Id))
            {
                return;
            }

            if (jpeg is null)
            {
                Status = "This dashboard doesn't fit in a 256 KiB picture: choose a simpler one or a lower quality.";
                IsPictureOld = true; // nothing is sent: the cooler turns black
                return;
            }

            if (!StoppedScreen.MaySend(notice is not null, Notice() is not null))
            {
                return; // the readings stopped (or came back) meanwhile: the next frame says so
            }

            try
            {
                await _service.SendAsync(_target.HardwareId, jpeg, stopped);
            }
            catch (Exception ex) when (ex is InvalidOperationException or IOException or ObjectDisposedException or OperationCanceledException)
            {
                // Disconnected mid-send, or the connection closed (app exit, reconnect); the store's state change stops the loop.
                if (!stopped.IsCancellationRequested)
                {
                    Status = "Waiting for the collector…";
                    IsPictureOld = true;
                }

                return;
            }

            if (!stopped.IsCancellationRequested || LastSent == sentBefore) // it did go out, but what runs now may have sent a newer one
            {
                ShowSent(upright, isLast: notice is not null || stopped.IsCancellationRequested);
            }

            if (stopped.IsCancellationRequested)
            {
                return; // the status says "Off" or what runs now
            }

            _stopped.Sent(notice is not null);
            if (notice is not null)
            {
                Status = StoppedText(notice);
                return;
            }

            _meter.Add(_clock.Elapsed);
            Status = StatusText(jpeg.Length, _meter.FramesPerSecond(_clock.Elapsed));
        }
        catch (Exception ex)
        {
            // Drawing failed (a broken template, out of memory for the bitmap): stop for a while instead of failing every tick.
            if (!stopped.IsCancellationRequested)
            {
                Fail($"Couldn't draw the screen: {ex.Message}", ex);
            }
        }
        finally
        {
            _busy = false;
            if (_redrawAfterSend)
            {
                _redrawAfterSend = false;
                _stopped.Sent(false);
                Redraw();
            }

            WaitForNextFrame();
        }
    }

    /// <summary>"No readings since 9:14 PM" while the readings are stopped and what is shown says so; else null.</summary>
    private string? Notice() => IsDisplayMode ? _service.NoReadingsForDisplay : _service.NoReadings;

    // ---- A picture, an animation, a slideshow -----------------------------------------------------------------------

    /// <summary>Starts a player for the current settings (a new one whenever they changed).</summary>
    private void RunMedia()
    {
        if (_importing)
        {
            StopPlayer();
            Status = "Copying the file…";
            IsPictureOld = true;
            return;
        }

        MediaPlayback playback;
        if (_settings.Content == ScreenContentMode.Slideshow)
        {
            if (_settings.SlideshowFolder is null)
            {
                Stop("Choose a folder of pictures or GIFs.");
                return;
            }

            playback = Playback(null, _settings.SlideshowFolder);
        }
        else
        {
            if (_settings.MediaPath is null)
            {
                Stop(_settings.Content == ScreenContentMode.Picture ? "Choose a picture." : "Choose a GIF or a video.");
                return;
            }

            playback = Playback(_settings.MediaPath, null);
        }

        if (_player is { } running && running.Playback == playback)
        {
            return;
        }

        StopPlayer();
        Status = "Starting…";
        var hardwareId = _target.HardwareId;
        _player = new ScreenMediaPlayer(playback, (jpeg, stop) => _service.SendAsync(hardwareId, jpeg, stop), _timer.Dispatcher, this);
        _player.Start();
    }

    private MediaPlayback Playback(string? path, string? folder) => new(
        _settings.Content,
        path,
        folder,
        _settings.SlideSeconds,
        _settings.Fit,
        _settings.GetBackgroundRgb(),
        _settings.Rotation,
        _settings.JpegQuality,
        _settings.MaxFramesPerSecond,
        _target.Width,
        _target.Height);

    void IScreenPlayerHost.OnFrameSent(ScreenMediaPlayer player, BitmapSource? preview, int bytes, double framesPerSecond)
    {
        if (!ReferenceEquals(player, _player))
        {
            return;
        }

        if (preview is not null)
        {
            Preview = preview;
            ShowSent(preview, isLast: false);
        }

        Status = StatusText(bytes, framesPerSecond);
    }

    void IScreenPlayerHost.OnProblem(ScreenMediaPlayer player, string status, Exception? error)
    {
        if (!ReferenceEquals(player, _player))
        {
            return;
        }

        if (error is null)
        {
            Status = status;
            IsPictureOld = true; // it goes on trying, but this one wasn't sent
            return;
        }

        Fail(status, error);
    }

    void IScreenPlayerHost.OnSkipped(ScreenMediaPlayer player, string status)
    {
        if (ReferenceEquals(player, _player))
        {
            Status = status;
        }
    }

    [RelayCommand]
    private async Task ChooseFileAsync()
    {
        var animation = _settings.Content == ScreenContentMode.Animation;
        var path = _service.PickFile(animation ? "GIF or video for the cooler screen" : "Picture for the cooler screen",
            animation ? MediaFiles.AnimationFilter : MediaFiles.PictureFilter);
        if (path is not null)
        {
            await UseFileAsync(path);
        }
    }

    internal async Task UseFileAsync(string path)
    {
        if (_importing)
        {
            return;
        }

        if (MediaFiles.KindOf(path) == MediaKind.Unknown)
        {
            Status = "That isn't a picture, GIF or video SpaceDeck knows (by its extension).";
            return;
        }

        _importing = true;
        StopPlayer();
        Status = "Copying the file…";
        IsPictureOld = true; // until the new one is sent
        string? stored = null;
        string? problem = null;
        try
        {
            stored = await Task.Run(() => MediaLibrary.Import(path));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            problem = $"Couldn't copy the file: {ex.Message}";
        }
        finally
        {
            _importing = false;
        }

        if (stored is null)
        {
            UpdateRunning(); // the one before goes on; the status line is its own again
            _service.ShowError(problem!);
            return;
        }

        _settings.MediaPath = stored;
        _retryPause.Reset();
        _settings.MediaName = Path.GetFileName(path);
        _service.Save();
        OnPropertyChanged(nameof(FileText));
        UpdateRunning();
    }

    [RelayCommand]
    private void ChooseFolder()
    {
        if (_service.PickFolder("Folder of pictures and GIFs for the cooler screen") is not { } folder)
        {
            return;
        }

        _settings.SlideshowFolder = folder;
        _retryPause.Reset();
        _service.Save();
        OnPropertyChanged(nameof(FolderText));
        UpdateRunning();
    }

    // ---- The dashboard's layout -------------------------------------------------------------------------------------

    /// <summary>The cooler screen row's "Reset to default layout": the built-in large-number layout for this screen.</summary>
    [RelayCommand]
    private void ResetLayout()
    {
        if (Dashboard is { } dashboard && _service.ResetLayout(dashboard, _target))
        {
            _service.UpdateScreenUse();
            UpdateRunning();
        }
    }

    /// <summary>The cooler screen row's "Edit layout": the dashboard page, editing this dashboard in the square frame.</summary>
    [RelayCommand]
    private void EditLayout()
    {
        if (Dashboard is { } dashboard)
        {
            _service.RequestEditLayout(dashboard);
        }
    }

    // ---- Status and errors ------------------------------------------------------------------------------------------

    /// <summary>"On · 24.0 fps · 38 KB", or for a slow pace "On · a frame every 2 s · 31 KB, sent 12:34:56".</summary>
    private string StatusText(int bytes, double framesPerSecond)
    {
        if (framesPerSecond >= 1)
        {
            return string.Create(CultureInfo.CurrentCulture, $"On · {framesPerSecond:0.0} fps · {Kilobytes(bytes)} KB");
        }

        return StatusText(bytes, IsMovingDisplay ? "a frame when a reading changes"
            : IsDrawnLive
            ? string.Create(CultureInfo.CurrentCulture, $"a frame every {_settings.IntervalSeconds} s")
            : _settings.Content == ScreenContentMode.Slideshow
                ? string.Create(CultureInfo.CurrentCulture, $"a picture every {_settings.SlideSeconds} s")
                : StillPicture);
    }

    private const string StillPicture = "a still picture, sent again every 5 s";

    private static string StatusText(int bytes, string pace) =>
        string.Create(CultureInfo.CurrentCulture, $"On · {pace} · {Kilobytes(bytes)} KB, sent {DateTime.Now:T}");

    private static int Kilobytes(int bytes) => Math.Max(1, (bytes + 512) / 1024);

    private void LogOnce(Exception ex)
    {
        var text = ex.ToString();
        if (text == _lastError)
        {
            return;
        }

        _lastError = text;
        LogFiles.Append(Path.Combine(AppSettings.Directory, "app-errors.log"),
            string.Create(CultureInfo.InvariantCulture, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss}  Cooler screen {_target.HardwareId}: {text}{Environment.NewLine}"));
    }
}

/// <summary>A picture the cooler was sent, upright, and when.</summary>
internal sealed record SentFrame(BitmapSource Picture, DateTime At);
