using System.Windows;

namespace SpaceDeck.App.Controls;

/// <summary>A skin value for a property of an own control that a view may also set itself.</summary>
internal static class SkinDefault
{
    /// <summary>
    /// Follows the skin's value unless XAML gave one. Call it from OnInitialized, not from the constructor: what a constructor
    /// sets is a local value, and in a DataTemplate it would win over the attributes there.
    /// </summary>
    public static void Follow(FrameworkElement element, DependencyProperty property, string key)
    {
        if (DependencyPropertyHelper.GetValueSource(element, property).BaseValueSource is BaseValueSource.Default or BaseValueSource.Inherited)
        {
            element.SetResourceReference(property, key);
        }
    }
}
