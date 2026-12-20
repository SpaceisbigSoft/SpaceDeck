using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using SpaceDeck.App.Themes;
using SpaceDeck.App.ViewModels;
using SpaceDeck.Core.Alerts;

namespace SpaceDeck.App.Widgets;

/// <summary>A fan or pump header row. Used on the Fans page and in the dashboard's Fans tile.</summary>
public partial class FanRowView : UserControl
{
    public static readonly DependencyProperty RowProperty = DependencyProperty.Register(
        nameof(Row), typeof(FanRow), typeof(FanRowView), new PropertyMetadata(null, OnRowChanged));

    public static readonly DependencyProperty BarWidthProperty = DependencyProperty.Register(
        nameof(BarWidth), typeof(GridLength), typeof(FanRowView), new PropertyMetadata(new GridLength(1, GridUnitType.Star)));

    public FanRowView()
    {
        InitializeComponent();

        // Don't keep listening to the sensors after the row leaves the screen (and resume if it comes back).
        Unloaded += (_, _) =>
        {
            if (Row is { } row)
            {
                Unsubscribe(row);
            }
        };
        Loaded += (_, _) =>
        {
            if (Row is { } row)
            {
                Subscribe(row);
                UpdateState();
            }
        };
    }

    public FanRow? Row
    {
        get => (FanRow?)GetValue(RowProperty);
        set => SetValue(RowProperty, value);
    }

    public GridLength BarWidth
    {
        get => (GridLength)GetValue(BarWidthProperty);
        set => SetValue(BarWidthProperty, value);
    }

    private static void OnRowChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var view = (FanRowView)d;
        if (e.OldValue is FanRow old)
        {
            view.Unsubscribe(old);
        }

        // Only while on screen: a row set on a view that is never loaded must not keep the view alive through the
        // sensor's event (Loaded subscribes later).
        if (e.NewValue is FanRow row && view.IsLoaded)
        {
            view.Subscribe(row);
        }

        view.UpdateState();
    }

    private void Subscribe(FanRow row)
    {
        Unsubscribe(row);
        row.Fan.PropertyChanged += OnSensorChanged;
        if (row.Duty is { } duty)
        {
            duty.PropertyChanged += OnSensorChanged;
        }
    }

    private void Unsubscribe(FanRow row)
    {
        row.Fan.PropertyChanged -= OnSensorChanged;
        if (row.Duty is { } duty)
        {
            duty.PropertyChanged -= OnSensorChanged;
        }
    }

    private void OnSensorChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(Services.SensorItem.Value) or nameof(Services.SensorItem.IsStale))
        {
            UpdateState();
        }
    }

    /// <summary>
    /// A header at 0 rpm that isn't being driven (parked, or nothing connected) fades back. One at 0 rpm while driven
    /// (stalled or unplugged), or one whose readings stopped, stays at full strength with an advisory glyph and a
    /// tooltip saying why: those are the rows worth a look, so they must not be the quietest ones.
    /// </summary>
    private void UpdateState()
    {
        var row = Row;
        string? advisory = null;
        if (row is { Fan.IsStale: true } or { Duty.IsStale: true }) // first: a stall needs both readings to be current
        {
            advisory = "No new reading for a few updates: the sensor stopped reporting.";
        }
        else if (row is { Duty: { } duty } && SensorAdvisories.IsStalled(row.Fan.Value, duty.Value))
        {
            advisory = $"0 rpm while driven at {duty.DisplayNumber}%: the fan may be stalled or unplugged.";
        }

        AdvisoryGlyph.Text = advisory is null ? StatusGlyphs.None : " " + StatusGlyphs.Advisory;
        RowGrid.ToolTip = advisory;
        RowGrid.Opacity = advisory is null && row is { Fan.Value: 0 } ? 0.4 : 1.0;
    }
}
