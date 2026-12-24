using System.Windows;
using SpaceDeck.App.ViewModels;

namespace SpaceDeck.App.Views;

/// <summary>
/// Tells a <see cref="CoolerScreenViewModel"/> whether its preview can be seen: only then it moves as the cooler does. In a
/// minimized window, or with Windows' animations off, it gets a picture a second.
/// </summary>
public static class PreviewWatch
{
    public static readonly DependencyProperty IsOnProperty = DependencyProperty.RegisterAttached("IsOn", typeof(bool), typeof(PreviewWatch), new PropertyMetadata(false, OnChanged));

    public static bool GetIsOn(DependencyObject element)
    {
        ArgumentNullException.ThrowIfNull(element);
        return (bool)element.GetValue(IsOnProperty);
    }

    public static void SetIsOn(DependencyObject element, bool value)
    {
        ArgumentNullException.ThrowIfNull(element);
        element.SetValue(IsOnProperty, value);
    }

    private static void OnChanged(DependencyObject element, DependencyPropertyChangedEventArgs e)
    {
        if (element is not FrameworkElement preview || e.NewValue is not true)
        {
            return;
        }

        Window? window = null;
        CoolerScreenViewModel? told = null;
        void Update(bool isThere)
        {
            // A page that goes away takes its data context first: the screen would never hear that nobody looks any more.
            var screen = preview.DataContext as CoolerScreenViewModel;
            if (told is not null && told != screen)
            {
                told.IsPreviewWatched = false;
            }

            told = screen;
            if (screen is not null)
            {
                screen.IsPreviewWatched = isThere && preview.IsVisible && window?.WindowState != WindowState.Minimized && SystemParameters.ClientAreaAnimation;
            }
        }

        void OnState(object? sender, EventArgs args) => Update(true);
        void Leave()
        {
            if (window is not null)
            {
                window.StateChanged -= OnState;
            }
        }

        preview.IsVisibleChanged += (_, _) => Update(preview.IsLoaded);
        preview.DataContextChanged += (_, _) => Update(preview.IsLoaded);
        preview.Loaded += (_, _) =>
        {
            Leave();
            window = Window.GetWindow(preview);
            if (window is not null)
            {
                window.StateChanged += OnState;
            }

            Update(true);
        };
        preview.Unloaded += (_, _) =>
        {
            Leave();
            Update(false);
        };
    }
}
