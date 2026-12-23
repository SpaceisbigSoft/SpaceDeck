using System.Windows;
using System.Windows.Controls;
using SpaceDeck.App.Themes;

namespace SpaceDeck.App.Controls;

/// <summary>
/// Shows its content with <see cref="ClassicTemplate"/> or <see cref="NewTemplate"/>, depending on the chosen look, and
/// switches live. This keeps the views from before 0.3 exactly as they were beside the new ones.
/// </summary>
public sealed class LookSwitch : ContentControl
{
    public static readonly DependencyProperty ClassicTemplateProperty = DependencyProperty.Register(
        nameof(ClassicTemplate), typeof(DataTemplate), typeof(LookSwitch), new PropertyMetadata(null, (d, _) => ((LookSwitch)d).Choose()));

    public static readonly DependencyProperty NewTemplateProperty = DependencyProperty.Register(
        nameof(NewTemplate), typeof(DataTemplate), typeof(LookSwitch), new PropertyMetadata(null, (d, _) => ((LookSwitch)d).Choose()));

    public LookSwitch()
    {
        Focusable = false;
        IsTabStop = false;

        // Listens only while shown: a static event would keep every closed window alive.
        Loaded += (_, _) =>
        {
            SkinManager.NewLookChanged -= OnNewLookChanged;
            SkinManager.NewLookChanged += OnNewLookChanged;
            Choose();
        };
        Unloaded += (_, _) => SkinManager.NewLookChanged -= OnNewLookChanged;
    }

    public DataTemplate? ClassicTemplate
    {
        get => (DataTemplate?)GetValue(ClassicTemplateProperty);
        set => SetValue(ClassicTemplateProperty, value);
    }

    /// <summary>Falls back to the classic one while a view has no new version.</summary>
    public DataTemplate? NewTemplate
    {
        get => (DataTemplate?)GetValue(NewTemplateProperty);
        set => SetValue(NewTemplateProperty, value);
    }

    private void OnNewLookChanged(object? sender, EventArgs e) => Choose();

    private void Choose() => ContentTemplate = SkinManager.NewLook ? NewTemplate ?? ClassicTemplate : ClassicTemplate;
}
