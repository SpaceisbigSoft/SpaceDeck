using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;

namespace SpaceDeck.App.Controls;

/// <summary>
/// A setting of the new look: title and explanation left, its control right. Its style is in Views/NewPages.xaml.
/// </summary>
public sealed class SettingRow : ContentControl
{
    /// <summary>The setting's key in <see cref="SpaceDeck.Core.Search.SettingsIndex"/>, for the search; null on other pages.</summary>
    public static readonly DependencyProperty KeyProperty = Text(nameof(Key));

    public static readonly DependencyProperty TitleProperty = Text(nameof(Title));

    public static readonly DependencyProperty HelpProperty = Text(nameof(Help));

    /// <summary>Why the setting can't be used now. While there is a reason, the control is unavailable and the reason stands in place of the explanation (see <see cref="KeepsHelp"/>).</summary>
    public static readonly DependencyProperty ReasonProperty = Text(nameof(Reason));

    /// <summary>The explanation stays above the reason: for a title that doesn't say by itself what the setting is for.</summary>
    public static readonly DependencyProperty KeepsHelpProperty =
        DependencyProperty.Register(nameof(KeepsHelp), typeof(bool), typeof(SettingRow), new PropertyMetadata(false));

    /// <summary>What came of the last change, or how it is going.</summary>
    public static readonly DependencyProperty StatusProperty = Text(nameof(Status));

    /// <summary>Something that went wrong or needs care; shown with the warning symbol.</summary>
    public static readonly DependencyProperty ProblemProperty = Text(nameof(Problem));

    /// <summary>The search has just jumped to this row.</summary>
    public static readonly DependencyProperty IsFoundProperty =
        DependencyProperty.Register(nameof(IsFound), typeof(bool), typeof(SettingRow), new PropertyMetadata(false));

    public SettingRow()
    {
        Focusable = false;
        IsTabStop = false;
    }

    public string? Key
    {
        get => (string?)GetValue(KeyProperty);
        set => SetValue(KeyProperty, value);
    }

    public string? Title
    {
        get => (string?)GetValue(TitleProperty);
        set => SetValue(TitleProperty, value);
    }

    public string? Help
    {
        get => (string?)GetValue(HelpProperty);
        set => SetValue(HelpProperty, value);
    }

    public string? Reason
    {
        get => (string?)GetValue(ReasonProperty);
        set => SetValue(ReasonProperty, value);
    }

    public bool KeepsHelp
    {
        get => (bool)GetValue(KeepsHelpProperty);
        set => SetValue(KeepsHelpProperty, value);
    }

    public string? Status
    {
        get => (string?)GetValue(StatusProperty);
        set => SetValue(StatusProperty, value);
    }

    public string? Problem
    {
        get => (string?)GetValue(ProblemProperty);
        set => SetValue(ProblemProperty, value);
    }

    public bool IsFound
    {
        get => (bool)GetValue(IsFoundProperty);
        set => SetValue(IsFoundProperty, value);
    }

    /// <summary>
    /// A switch or list has no words of its own: a screen reader says the row's title and explanation.
    /// Buttons keep their own words. WPF takes no null for either, and not every row has an explanation.
    /// </summary>
    protected override void OnContentChanged(object oldContent, object newContent)
    {
        base.OnContentChanged(oldContent, newContent);
        if (newContent is Control control and (ToggleButton or not ButtonBase) && control.ReadLocalValue(AutomationProperties.NameProperty) == DependencyProperty.UnsetValue)
        {
            control.SetBinding(AutomationProperties.NameProperty, new Binding(nameof(Title)) { Source = this, TargetNullValue = "" });
            control.SetBinding(AutomationProperties.HelpTextProperty, new Binding(nameof(Help)) { Source = this, TargetNullValue = "" });
        }
    }

    private static DependencyProperty Text(string name) =>
        DependencyProperty.Register(name, typeof(string), typeof(SettingRow), new PropertyMetadata(null));
}

/// <summary>true → null; false → the parameter, the words why a <see cref="SettingRow"/> can't be used.</summary>
public sealed class ReasonUnlessConverter : IValueConverter
{
    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture) => value is true ? null : parameter;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => Binding.DoNothing;
}

/// <summary>A status, except the bare "Off" that the switch beside it says already.</summary>
public sealed class StatusBesideSwitchConverter : IValueConverter
{
    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture) => value is "Off" ? null : value;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => Binding.DoNothing;
}

/// <summary>A message both looks show, in the words of the new one (<see cref="SpaceDeck.Core.Formatting.PlainWords"/>).</summary>
public sealed class PlainWordsConverter : IValueConverter
{
    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        SpaceDeck.Core.Formatting.PlainWords.Of(value as string);

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => Binding.DoNothing;
}
