using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Threading;

namespace SpaceDeck.App.Tests;

/// <summary>An open tooltip must not stop the app's timers.</summary>
public sealed class ToolTipTimeTests
{
    /// <summary>
    /// WPF closes a tooltip by a timer. With its standard time, the longest there is, WPF takes that one for the next to come
    /// when another is already due, and none of them runs until the tooltip is closed.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ATimerThatIsLate_StillRuns_WhileATooltipIsOpen(bool isInText) => WpfApp.Run(true, () =>
    {
        var ran = 0;
        var late = new DispatcherTimer(DispatcherPriority.Normal) { Interval = TimeSpan.FromMilliseconds(20) };
        late.Tick += (_, _) => ran++;
        var tooltip = new DispatcherTimer(DispatcherPriority.Normal) { Interval = TimeSpan.FromMilliseconds(ToolTipService.GetShowDuration(isInText ? new Run() : new Button())) };
        try
        {
            late.Start();
            Thread.Sleep(100); // the app was busy
            tooltip.Start(); // as PopupControlService does when the tooltip opens
            for (var watch = Stopwatch.StartNew(); ran < 3 && watch.ElapsedMilliseconds < 3000;)
            {
                WpfApp.Settle();
                Thread.Sleep(5);
            }

            Assert.True(ran >= 3, $"The timer ran {ran} times.");
        }
        finally
        {
            late.Stop();
            tooltip.Stop();
        }
    });

    /// <summary>Else a tooltip's binding in a template looks at the wrong object first, and writes an error for each.</summary>
    [Fact]
    public void TheDataContext_IsMadeKnownBeforeTheTooltip() => WpfApp.Run(true, () =>
        Assert.True(FrameworkElement.DataContextProperty.GlobalIndex < ToolTipService.ToolTipProperty.GlobalIndex));
}
