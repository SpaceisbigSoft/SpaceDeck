using System.ComponentModel;
using System.Globalization;
using System.Windows.Data;
using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using SpaceDeck.App.Themes;
using SpaceDeck.Core.Dashboards;
using SpaceDeck.Core.Formatting;

namespace SpaceDeck.App.ViewModels;

/// <summary>
/// A section's choices for its bars and numbers (style, near the maximum, colours), as the tile editor and, in the new
/// look, the sidebar builder offer them.
/// </summary>
public sealed partial class BarChoicesViewModel : ObservableObject
{
    private readonly HashSet<string> _changed = new(StringComparer.Ordinal);

    [ObservableProperty]
    private Option<string> _barStyle = SectionBarChoices.Style(SectionBars.Steps5);

    [ObservableProperty]
    private Option<string> _fanNumbers = SectionBarChoices.FanNumber(SectionBars.Rpm);

    /// <summary>How a section's bars show they are near their maximum (<see cref="SectionColours.NearMax"/>).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasNearMaxThresholds))]
    private Option<string> _nearMax = SectionBarChoices.NearMax(null);

    /// <summary>The percent of a bar from which it turns amber (<see cref="SectionColours.NearMaxWarn"/>); blank = 80.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(FirstStart), nameof(FirstStarts))]
    private string _nearMaxWarnText = Text(SectionColours.DefaultWarnPercent);

    /// <summary>The percent of a bar from which it turns red (<see cref="SectionColours.NearMaxCritical"/>); blank = 90.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SecondStart), nameof(SecondStarts))]
    private string _nearMaxCriticalText = Text(SectionColours.DefaultCriticalPercent);

    /// <summary>The colour of a section's numbers (<see cref="SectionColours.TextColor"/>).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasOwnTextColor))]
    private Option<string> _textColor = SectionBarChoices.TextColor(null);

    /// <summary>With "a colour of its own": which one (<see cref="SectionColours.TextAccent"/>).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(NumberColour))]
    private Option<int?> _textAccent;

    /// <summary>The bars' colour (any other tile's colour in the editor).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(BarColour))]
    private Option<int?> _accent;

    public BarChoicesViewModel()
    {
        _accent = AccentOptions[0];
        _textAccent = TextAccentOptions[0];
        PropertyChanged += (_, e) => _changed.Add(e.PropertyName ?? "");
        (Colours, _colourOf) = NamedColours();
    }

    /// <summary>A section's bar styles (one for every bar in the section).</summary>
    public IReadOnlyList<Option<string>> BarStyles => SectionBarChoices.Styles;

    /// <summary>A section's fan numbers: RPM or percent of the fan's maximum (with or without bars).</summary>
    public IReadOnlyList<Option<string>> FanNumberChoices => SectionBarChoices.FanNumbers;

    public IReadOnlyList<Option<string>> NearMaxChoices => SectionBarChoices.NearMaxModes;

    public IReadOnlyList<Option<string>> TextColorChoices => SectionBarChoices.TextColors;

    public IReadOnlyList<Option<int?>> AccentOptions { get; } =
        [new("Ink (default)", null), new("Color 1", 0), new("Color 2", 1), new("Color 3", 2), new("Color 4", 3), new("Color 5", 4), new("Color 6", 5)];

    /// <summary>The colours a section's numbers can have of their own (the skin's six series colours).</summary>
    public IReadOnlyList<Option<int?>> TextAccentOptions => [.. AccentOptions.Where(a => a.Value is not null)];

    public bool HasOwnTextColor => TextColor.Value == SectionColours.Own;

    /// <summary>The amber and red thresholds show only while near-maximum colours are on.</summary>
    public bool HasNearMaxThresholds => NearMax.Value != SectionColours.Off;

    /// <summary>The user has chosen something since these were loaded.</summary>
    public bool IsChanged => _changed.Count > 0;

    /// <summary>What is chosen now counts as unchanged.</summary>
    public void Settle() => _changed.Clear();

    // ── The new look's wording of the same choices ──────────────────────

    /// <summary>What the skin's ink is called: "White" on a dark ground, "Black" on a light one.</summary>
    public string Ink { get; } = SkinManager.Brush("Skin.Text") is SolidColorBrush { Color: var ink } && ink.R + ink.G + ink.B < 384 ? "Black" : "White";

    public string NumberHint => $"With a warning, the number is always {Ink.ToLower(CultureInfo.CurrentCulture)}.";

    public string BarColourHint => $"{Ink}, or one of this look’s colours.";

    /// <summary>The skin's colours by name; one that looks like the ink is left out.</summary>
    public IReadOnlyList<Option<int?>> Colours { get; }

    private readonly Dictionary<int, Option<int?>> _colourOf;

    public Option<int?> BarColour
    {
        get => Accent.Value is { } a ? _colourOf[SectionColours.NormalizeAccent(a)] : Colours[0];
        set
        {
            if (value is not null)
            {
                Accent = AccentOptions.First(o => o.Value == value.Value);
            }
        }
    }

    /// <summary>The numbers' colour of their own.</summary>
    public Option<int?> NumberColour
    {
        get => _colourOf[SectionColours.NormalizeAccent(TextAccent.Value)];
        set
        {
            if (value?.Value is { } a)
            {
                TextAccent = TextAccentOptions.First(o => o.Value == a);
            }
        }
    }

    /// <summary>The colours numbers can have of their own.</summary>
    public IReadOnlyList<Option<int?>> NumberColours => [.. Colours.Where(c => c.Value is not null)];

    public IReadOnlyList<string> FirstStarts => Starts(NearMaxWarnText, SectionColours.DefaultWarnPercent);

    public IReadOnlyList<string> SecondStarts => Starts(NearMaxCriticalText, SectionColours.DefaultCriticalPercent);

    /// <summary>"80 %".</summary>
    public string FirstStart
    {
        get => Percent(NearMaxWarnText, SectionColours.DefaultWarnPercent);
        set => NearMaxWarnText = value is null ? NearMaxWarnText : value.TrimEnd('%').Trim();
    }

    public string SecondStart
    {
        get => Percent(NearMaxCriticalText, SectionColours.DefaultCriticalPercent);
        set => NearMaxCriticalText = value is null ? NearMaxCriticalText : value.TrimEnd('%').Trim();
    }

    // ── Loading and saving ──────────────────────────────────────────────

    public void Load(TileSpec spec)
    {
        ArgumentNullException.ThrowIfNull(spec);
        Accent = AccentOptions.FirstOrDefault(a => a.Value == spec.Accent) ?? AccentOptions[0];
        if (spec.Type == WidgetType.Section)
        {
            var bars = SectionBars.Of(spec);
            BarStyle = SectionBarChoices.Style(bars.Style);
            FanNumbers = SectionBarChoices.FanNumber(bars.FanNumbers);
            var colours = SectionColours.Of(spec);
            NearMax = SectionBarChoices.NearMax(colours.NearMax);
            TextColor = SectionBarChoices.TextColor(colours.TextColor);
            TextAccent = TextAccentOptions.FirstOrDefault(a => a.Value == colours.TextAccent) ?? TextAccentOptions[0];
            NearMaxWarnText = Text(colours.NearMaxWarn);
            NearMaxCriticalText = Text(colours.NearMaxCritical);
        }

        Settle();
    }

    /// <summary>Whether the thresholds make sense: whole percents within 1–100, blank for the default (80 / 90), red above amber.</summary>
    public bool Check(out string? problem)
    {
        problem = null;
        if (!HasNearMaxThresholds)
        {
            return true;
        }

        if (!TryPercent(NearMaxWarnText, "Amber from", out var warn, ref problem) || !TryPercent(NearMaxCriticalText, "Red from", out var critical, ref problem))
        {
            return false;
        }

        if ((critical ?? SectionColours.DefaultCriticalPercent) <= (warn ?? SectionColours.DefaultWarnPercent))
        {
            problem = SkinManager.NewLook ? "“Starts at”: the second must be above the first." : "Red must start above amber.";
            return false;
        }

        return true;
    }

    /// <summary>
    /// Writes the choices into a section. With near-maximum off, its thresholds stay as they are; so does which kinds of row
    /// are bars (sections saved before rows chose for themselves).
    /// </summary>
    public void ApplyTo(TileSpec spec)
    {
        ArgumentNullException.ThrowIfNull(spec);
        string? ignored = null;
        int? warn = spec.NearMaxWarn, critical = spec.NearMaxCritical;
        if (HasNearMaxThresholds)
        {
            TryPercent(NearMaxWarnText, "", out warn, ref ignored);
            TryPercent(NearMaxCriticalText, "", out critical, ref ignored);
        }

        var (first, second) = SectionColours.NormalizeThresholds(warn, critical);
        (SectionBars.Of(spec) with { Style = BarStyle.Value, FanNumbers = FanNumbers.Value }).ApplyTo(spec);
        new SectionColours(NearMax.Value, TextColor.Value, TextAccent.Value ?? 0, first, second).ApplyTo(spec);
        spec.Accent = Accent.Value;
    }

    /// <summary>Writes only what the user changed here: every section keeps the rest as it had it.</summary>
    public void ApplyChangesTo(TileSpec spec)
    {
        var own = new BarChoicesViewModel();
        own.Load(spec);
        own.BarStyle = Pick(nameof(BarStyle), BarStyle, own.BarStyle);
        own.FanNumbers = Pick(nameof(FanNumbers), FanNumbers, own.FanNumbers);
        own.NearMax = Pick(nameof(NearMax), NearMax, own.NearMax);
        own.TextColor = Pick(nameof(TextColor), TextColor, own.TextColor);
        own.TextAccent = Pick(nameof(TextAccent), TextAccent, own.TextAccent);
        own.Accent = Pick(nameof(Accent), Accent, own.Accent);
        if (_changed.Contains(nameof(NearMaxWarnText)) || _changed.Contains(nameof(NearMaxCriticalText)))
        {
            // Together: one of them alone could end up on the wrong side of a section's own other one.
            (own.NearMaxWarnText, own.NearMaxCriticalText) = (NearMaxWarnText, NearMaxCriticalText);
        }

        own.ApplyTo(spec);

        T Pick<T>(string name, T chosen, T had) => _changed.Contains(name) ? chosen : had;
    }

    private static bool TryPercent(string text, string what, out int? value, ref string? problem)
    {
        value = null;
        if (string.IsNullOrWhiteSpace(text))
        {
            return true;
        }

        if (int.TryParse(text.Trim().TrimEnd('%').TrimEnd(), NumberStyles.Integer, CultureInfo.CurrentCulture, out var parsed) && parsed is >= 1 and <= 100)
        {
            value = parsed;
            return true;
        }

        problem = $"{what} must be a whole number from 1 to 100.";
        return false;
    }

    /// <summary>50 to 100 % in steps of 5, and the one it has now if that is another.</summary>
    private static List<string> Starts(string now, int usual) =>
        [.. Enumerable.Range(10, 11).Select(i => i * 5).Append(Number(now, usual)).Distinct().Order().Select(i => Text(i) + " %")];

    private static string Percent(string text, int usual) => Text(Number(text, usual)) + " %";

    private static int Number(string text, int usual)
    {
        string? ignored = null;
        return TryPercent(text, "", out var value, ref ignored) ? value ?? usual : usual;
    }

    private static string Text(int percent) => percent.ToString(CultureInfo.CurrentCulture);

    private (IReadOnlyList<Option<int?>> Shown, Dictionary<int, Option<int?>> BySeries) NamedColours()
    {
        static Color Of(string key) => (SkinManager.Brush(key) as SolidColorBrush)?.Color ?? System.Windows.Media.Colors.Gray;
        var ink = Of("Skin.Text");
        var series = Enumerable.Range(0, 6).Select(i => (Index: i, Color: Of($"Skin.Series.{i}"))).ToList();
        var own = series.Where(s => s.Color != ink).ToList();
        var names = ColorNames.Distinct(own.Select(s => (s.Color.R, s.Color.G, s.Color.B)));
        var first = new Option<int?>(Ink, null);
        var shown = own.Select((s, i) => new Option<int?>(names[i], s.Index)).ToList();
        return ([first, .. shown], series.ToDictionary(s => s.Index, s => shown.Find(o => o.Value == s.Index) ?? first));
    }
}

/// <summary>
/// Ties a radio button to one of a section's choices: ConverterParameter = its keys, the first being the one that a click
/// chooses ("steps5 steps2": a saved 2 % meter counts as small steps and stays what it was until another is picked).
/// </summary>
public sealed class SectionChoiceConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is Option<string> option && Keys(parameter).Contains(option.Value, StringComparer.Ordinal);

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is not true)
        {
            return Binding.DoNothing;
        }

        var key = Keys(parameter)[0];
        return (object?)new[] { SectionBarChoices.Styles, SectionBarChoices.NearMaxModes, SectionBarChoices.TextColors, SectionBarChoices.FanNumbers }
            .SelectMany(list => list).FirstOrDefault(o => o.Value == key) ?? Binding.DoNothing;
    }

    private static string[] Keys(object? parameter) => ((string?)parameter ?? "").Split(' ');
}
