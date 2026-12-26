using System.Globalization;
using System.Windows;
using System.Windows.Data;
using System.Windows.Media;
using SpaceDeck.App.Services;
using SpaceDeck.Core.Model;
using SpaceDeck.Core.Status;

namespace SpaceDeck.App.Themes;

/// <summary>RailStatus, ValueLevel, AlertLevel, DiagnosticState, NoticeSeverity or StatusSeverity → skin status brush (Ok/Warning/Critical/Unknown).</summary>
public sealed class StatusToBrushConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) => value switch
    {
        RailStatus.Ok => SkinManager.Brush("Skin.Ok"),
        RailStatus.Warning or ValueLevel.Warning => SkinManager.Brush("Skin.Warning"),
        RailStatus.Critical or ValueLevel.Critical => SkinManager.Brush("Skin.Critical"),
        ValueLevel.Normal => SkinManager.Brush("Skin.Text"),
        SpaceDeck.Core.Alerts.AlertLevel.Warning => SkinManager.Brush("Skin.Warning"),
        SpaceDeck.Core.Alerts.AlertLevel.Critical => SkinManager.Brush("Skin.Critical"),
        SpaceDeck.Core.Alerts.AlertLevel.Normal => SkinManager.Brush("Skin.Ok"),
        SpaceDeck.App.ViewModels.DiagnosticState.Ok => SkinManager.Brush("Skin.Ok"),
        SpaceDeck.App.ViewModels.DiagnosticState.Info => SkinManager.Brush("Skin.TextMuted"),
        SpaceDeck.App.ViewModels.DiagnosticState.Warning => SkinManager.Brush("Skin.Warning"),
        SpaceDeck.App.ViewModels.DiagnosticState.Error => SkinManager.Brush("Skin.Critical"),
        SpaceDeck.Core.Alerts.NoticeSeverity.Info => SkinManager.Brush("Skin.TextMuted"),
        SpaceDeck.Core.Alerts.NoticeSeverity.Warning => SkinManager.Brush("Skin.Warning"),
        SpaceDeck.Core.Alerts.NoticeSeverity.Critical => SkinManager.Brush("Skin.Critical"),
        StatusSeverity.Calm or StatusSeverity.Waiting or StatusSeverity.Info => SkinManager.Brush("Skin.TextMuted"),
        StatusSeverity.Warning => SkinManager.Brush("Skin.Warning"),
        StatusSeverity.Critical => SkinManager.Brush("Skin.Critical"),
        _ => SkinManager.Brush("Skin.Unknown"),
    };

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => Binding.DoNothing;
}

/// <summary>
/// Status glyphs (Segoe Fluent Icons / MDL2 code points, drawn with the IconFont resource) so a state never shows by
/// colour alone: a triangle for warnings, a crossed circle for critical, an "i" for advisories (a fan reading 0 rpm
/// while driven, a sensor that stopped reporting).
/// </summary>
public static class StatusGlyphs
{
    public const string Warning = "\uE7BA";

    public const string Critical = "\uEA39";

    public const string Advisory = "\uE946";

    /// <summary>A check mark: everything is fine.</summary>
    public const string Calm = "\uE73E";

    /// <summary>A ring: waiting, or something to know that is no problem.</summary>
    public const string Ring = "\uEA3A";

    /// <summary>
    /// What a glyph Run shows when there is nothing to flag: one space, not "". WPF draws an empty Run set in the icon
    /// font as two missing-glyph boxes (seen on the PC 2026-12-05); a space draws as a space.
    /// </summary>
    public const string None = " ";
}

/// <summary>
/// A status → its glyph (<see cref="StatusGlyphs"/>), or <see cref="StatusGlyphs.None"/> when there is nothing to flag. Accepts ValueLevel,
/// AlertLevel, RailStatus, DiagnosticState, NoticeSeverity and StatusSeverity, and true (advisory, for flags such as IsStale).
/// Parameter "after" puts a space before the glyph, "before" one after it, for use in a Run next to text.
/// </summary>
public sealed class StatusToGlyphConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var glyph = value switch
        {
            ValueLevel.Warning or RailStatus.Warning or SpaceDeck.Core.Alerts.AlertLevel.Warning
                or SpaceDeck.App.ViewModels.DiagnosticState.Warning or SpaceDeck.Core.Alerts.NoticeSeverity.Warning or StatusSeverity.Warning => StatusGlyphs.Warning,
            ValueLevel.Critical or RailStatus.Critical or SpaceDeck.Core.Alerts.AlertLevel.Critical
                or SpaceDeck.App.ViewModels.DiagnosticState.Error or SpaceDeck.Core.Alerts.NoticeSeverity.Critical or StatusSeverity.Critical => StatusGlyphs.Critical,
            StatusSeverity.Calm => StatusGlyphs.Calm,
            StatusSeverity.Waiting or StatusSeverity.Info => StatusGlyphs.Ring,
            true or SpaceDeck.Core.Alerts.NoticeSeverity.Info => StatusGlyphs.Advisory,
            _ => "",
        };

        return glyph.Length == 0 ? StatusGlyphs.None : (parameter as string) switch
        {
            "after" => " " + glyph,
            "before" => glyph + " ",
            _ => glyph,
        };
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => Binding.DoNothing;
}

/// <summary>Series color index (int) → the skin's Skin.Series.N brush; null → the skin's ink.</summary>
public sealed class SeriesBrushConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is int i ? SkinManager.Brush($"Skin.Series.{((i % 6) + 6) % 6}") : SkinManager.Brush("Skin.Text");

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => Binding.DoNothing;
}

/// <summary>
/// For the buttons of a segmented choice: checked while the value is the parameter ("Fans", "300"); checking one sets it.
/// </summary>
public sealed class IsConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        string.Equals(System.Convert.ToString(value, CultureInfo.InvariantCulture), parameter as string, StringComparison.Ordinal);

    // The button that was let go says nothing: the new one sets the value.
    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is true ? System.Convert.ChangeType(parameter, targetType, CultureInfo.InvariantCulture) : Binding.DoNothing;
}

/// <summary>true ↔ false.</summary>
public sealed class NotConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) => value is not true;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => value is not true;
}

public sealed class ConnectionStateToBrushConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) => value switch
    {
        ConnectionState.Connected => SkinManager.Brush("Skin.Connected"),
        ConnectionState.Connecting => SkinManager.Brush("Skin.Connecting"),
        _ => SkinManager.Brush("Skin.Disconnected"),
    };

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => Binding.DoNothing;
}

/// <summary>Collapsed for null, empty strings, false, zero and RailStatus.Unknown; visible otherwise. Parameter "invert" flips it.</summary>
public sealed class VisibleWhenConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var visible = value switch
        {
            null => false,
            bool b => b,
            string s => s.Length > 0,
            RailStatus r => r != RailStatus.Unknown,
            int i => i > 0,
            _ => true,
        };

        if (parameter is string p && p.Equals("invert", StringComparison.OrdinalIgnoreCase))
        {
            visible = !visible;
        }

        return visible ? Visibility.Visible : parameter is "hidden" ? Visibility.Hidden : Visibility.Collapsed; // "hidden" keeps its room
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => Binding.DoNothing;
}

/// <summary>Nullable float → double for numeric dependency properties; null becomes NaN (drawn as "no data").</summary>
public sealed class ToDoubleConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) => value switch
    {
        float f => (double)f,
        double d => d,
        int i => (double)i,
        _ => double.NaN,
    };

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => Binding.DoNothing;
}

/// <summary>Binding converter for times shown in XAML (follows the clock-format setting).</summary>
public sealed class TimeTextConverter : IValueConverter
{
    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is DateTime time ? SpaceDeck.App.Services.Appearance.Time(time, seconds: parameter as string == "seconds") : parameter is null ? null : "no data yet";

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => Binding.DoNothing;
}
