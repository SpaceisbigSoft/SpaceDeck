using System.Windows;
using System.Windows.Controls;
using SpaceDeck.App.Controls;
using SpaceDeck.Core.Dashboards;

namespace SpaceDeck.App.Tests;

public sealed partial class DevicesTileTests
{
    /// <summary>The Core rules count with the heights that the view really has: a tile is made as high as its card.</summary>
    [Fact]
    public void ACard_IsAsHighAsTheRulesSay() => WpfApp.Run(true, () =>
    {
        foreach (var (look, item) in new[] { (ReadingBoxLook.Core, CardFlow.SmallHeight), (ReadingBoxLook.Normal, CardFlow.NormalHeight), (ReadingBoxLook.Wide, CardFlow.BesideHeight), (ReadingBoxLook.Large, CardFlow.LargeHeight) })
        {
            Assert.Equal(item, ReadingBox.HeightOf(look));
        }

        using var pc = new Pc(IntelPc());
        WpfApp.Show(() => new Views.DashboardCanvas { DataContext = pc.Dashboard }, 1090, 900, view =>
        {
            var frames = All<DeviceCardFrame>(view);
            Assert.NotEmpty(frames);
            foreach (var frame in frames)
            {
                var tile = (ViewModels.TileViewModel)frame.DataContext;
                var height = DeviceTiles.HeadHeight + CardFlow.Place(CardFlow.Items(tile.Devices!.Card!, tile.Spec), CardFlow.UnitsFor(frame.ActualWidth)).Height + DeviceTiles.FootHeight;
                Assert.Equal(height, frame.DesiredSize.Height, 3.0); // the headings' font; the tile itself ends on a row of the grid

                // There its last line stands, whatever is left above it.
                var scroller = All<ScrollViewer>(view).Single(s => ReferenceEquals(s.Content, frame));
                var choose = All<Button>(frame).Last();
                Assert.Equal(0, scroller.ScrollableHeight);
                Assert.InRange(scroller.ViewportHeight - choose.TranslatePoint(new Point(0, choose.ActualHeight), scroller).Y, 0, DeviceTiles.FootHeight / 2);
            }
        });
    });
}
