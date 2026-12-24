using System.Windows;

namespace SpaceDeck.App.Controls;

/// <summary>
/// Which full-load colour the bars below an element have: the deep blue in the sidebar, a quieter one (Skin.FullLoad.Quiet) on
/// dashboards, where the blue clashed with the white (owner, 2026-12-23).
/// </summary>
public static class FullLoadTone
{
    public static readonly DependencyProperty IsStrongProperty = DependencyProperty.RegisterAttached(
        "IsStrong", typeof(bool), typeof(FullLoadTone),
        new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.Inherits | FrameworkPropertyMetadataOptions.AffectsRender));

    public static bool GetIsStrong(DependencyObject element)
    {
        ArgumentNullException.ThrowIfNull(element);
        return (bool)element.GetValue(IsStrongProperty);
    }

    public static void SetIsStrong(DependencyObject element, bool value)
    {
        ArgumentNullException.ThrowIfNull(element);
        element.SetValue(IsStrongProperty, value);
    }
}
