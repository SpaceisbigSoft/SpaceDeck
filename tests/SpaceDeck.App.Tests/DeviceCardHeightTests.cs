using SpaceDeck.App.Controls;
using SpaceDeck.Core.Dashboards;

namespace SpaceDeck.App.Tests;

public sealed partial class DevicesTileTests
{
    /// <summary>The Core rules count with the heights that the view really has: a tile is made as high as its card.</summary>
    [Fact]
    public void ACard_IsAsHighAsTheRulesSay() => WpfApp.Run(true, () =>
    {
        foreach (var (look, item) in new[] { (ReadingBoxLook.Core, CardFlow.SmallHeight), (ReadingBoxLook.Normal, CardFlow.NormalHeight), (ReadingBoxLook.Wide, CardFlow.BesideHeight) })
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
                var card = ((ViewModels.TileViewModel)frame.DataContext).Devices!.Card!;
                var height = DeviceTiles.HeadHeight + CardFlow.Place(CardFlow.Items(card, new TileSpec()), CardFlow.UnitsFor(frame.ActualWidth)).Height + DeviceTiles.FootHeight;
                Assert.Equal(height, frame.ActualHeight, 3.0); // the headings' font
            }
        });
    });
}
