using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Input;
using SpaceDeck.App.Controls;
using SpaceDeck.App.Services;
using SpaceDeck.App.ViewModels;
using SpaceDeck.App.Views;
using SpaceDeck.Core.Dashboards;

namespace SpaceDeck.App.Tests;

/// <summary>Readings and headings dragged on the real dashboard while its layout is edited, by positions instead of a mouse.</summary>
public sealed partial class DevicesTileTests
{
    /// <summary>The dashboard page's canvas in edit mode, with a pointer.</summary>
    private sealed class Editor(Pc pc, DashboardCanvas canvas)
    {
        public DashboardCanvas Canvas => canvas;

        public DashboardGridPanel Grid => All<DashboardGridPanel>(canvas)[0];

        public ReadingHandle Handle(TileViewModel tile, string label)
        {
            WpfApp.Settle();
            canvas.UpdateLayout();
            return All<ReadingHandle>(canvas.HandlesOf(tile)!).Single(h => h.Entry.Label == label);
        }

        public ReadingHandle Handle(string key, string label) => Handle(pc.Tile(key), label);

        /// <summary>A place on a reading: 0 = its left or upper edge, 1 = the other one.</summary>
        public Point On(ReadingHandle handle, double x = 0.5, double y = 0.5) => handle.TranslatePoint(new Point(handle.ActualWidth * x, handle.ActualHeight * y), Grid);

        public Point On(string key, string label, double x = 0.5, double y = 0.5) => On(Handle(key, label), x, y);

        public Point FreeCell(int col, int row) => new((col * Grid.ColumnPitch) + 5, (row * DashboardGridPanel.RowPitch) + 5);

        public int BottomRow => pc.Dashboard.Tiles.Max(t => t.Row + t.RowSpan);

        public void Hold(ReadingHandle handle, Point to, bool onGrip = false)
        {
            var from = On(handle, onGrip ? 1 : 0.5, onGrip ? 1 : 0.5);
            Assert.True(canvas.PressReading(handle, from, onGrip));
            canvas.DragReadingTo(from + ((to - from) / 2));
            canvas.DragReadingTo(to);
        }

        public void Drag(ReadingHandle handle, Point to, bool onGrip = false)
        {
            Hold(handle, to, onGrip);
            canvas.DropReading();
            WpfApp.Settle();
            canvas.UpdateLayout();
        }

        public T Part<T>(string name) where T : FrameworkElement => (T)canvas.FindName(name);
    }

    private static void Edit(Pc pc, Action<Editor> test, double width = 1090, double height = 900, Action<DashboardCanvas>? prepare = null)
    {
        pc.Dashboards.IsEditing = true;
        var errors = WpfApp.Show(() =>
        {
            var canvas = new DashboardCanvas { DataContext = pc.Dashboard };
            prepare?.Invoke(canvas);
            return canvas;
        }, width, height, view => test(new Editor(pc, (DashboardCanvas)view)));
        BindingErrors.AssertNone(errors);
    }

    /// <summary>Every handle lies on its reading, wherever the dashboard is scrolled to and however large it is drawn.</summary>
    [Theory]
    [InlineData(1, 0)]
    [InlineData(1, 400)]
    [InlineData(1.3, 200)]
    [InlineData(0.8, 0)]
    public void AHandle_LiesOnEveryReadingAndHeading(double scale, double scrolled) => WpfApp.Run(true, () =>
    {
        using var pc = new Pc(IntelPc());
        Edit(pc, e =>
        {
            e.Part<ScrollViewer>("Scroller").ScrollToVerticalOffset(scrolled);
            e.Canvas.UpdateLayout();
            WpfApp.Settle();
            foreach (var tile in pc.Dashboard.Tiles)
            {
                var handles = e.Canvas.HandlesOf(tile)!;
                Assert.Equal(tile.Devices!.Entries.Select(x => x.Id).Order(), All<ReadingHandle>(handles).Select(h => h.Entry.Id).Order());
                foreach (var handle in All<ReadingHandle>(handles))
                {
                    var drawn = handles.Items!.ElementOf(handle.Entry.Id)!;
                    var (a, b) = (handle.TranslatePoint(default, e.Canvas), drawn.TranslatePoint(default, e.Canvas));
                    Assert.True((a - b).Length < 1, $"{handle.Entry.Label}: {a} for {b}");
                    Assert.Equal(drawn.ActualWidth, handle.ActualWidth, 0);
                }
            }

            // And what is dragged there goes there.
            var before = Labels(pc.Of(Cpu));
            e.Drag(e.Handle(Cpu, "Power"), e.On(Cpu, before[0], 0.2));
            Assert.Equal(["Power", .. before.Where(l => l != "Power")], Labels(pc.Of(Cpu)));
        }, prepare: c => c.SetContentSize(false, scale));
    });

    [Fact]
    public void WithinACard_OneStep_AndUndoTakesItBack() => WpfApp.Run(true, () =>
    {
        using var pc = new Pc(IntelPc());
        var (start, steps) = (pc.Saved, pc.Dashboards.UndoText);
        Edit(pc, e =>
        {
            var before = Labels(pc.Of(Cpu));
            var handle = e.Handle(Cpu, "Load");
            e.Drag(handle, e.On(Cpu, "Power", 0.8));
            var after = Labels(pc.Of(Cpu)).ToList();
            Assert.Equal(after.IndexOf("Power") + 1, after.IndexOf("Load"));
            Assert.Equal(before.Order(), after.Order());
            Assert.NotEqual(start, pc.Saved);
            Assert.Equal("Undo: move Load", pc.Dashboards.UndoText);
            Assert.Same(handle, e.Handle(Cpu, "Load")); // it keeps the focus

            pc.Dashboards.UndoCommand.Execute(null);
            Assert.Equal(before, Labels(pc.Of(Cpu)));
            Assert.Equal(start, pc.Saved);
            Assert.Equal(steps, pc.Dashboards.UndoText);
            pc.Dashboards.RedoCommand.Execute(null);
            Assert.Equal(after, Labels(pc.Of(Cpu)));

            // A heading the same way, with its section.
            var board = Labels(pc.Of(DeviceCards.BoardKey));
            e.Drag(e.Handle(DeviceCards.BoardKey, "Voltages"), e.On(e.Canvas.HandlesOf(pc.Tile(DeviceCards.BoardKey))!.HandleOf("#system")!, 0.5, 0.2));
            Assert.Equal(["Voltages", "+12V", "+5V", .. board.Where(l => l is not ("Voltages" or "+12V" or "+5V"))], Labels(pc.Of(DeviceCards.BoardKey)));
        });
    });

    [Fact]
    public void OntoAnotherCard_ItLivesThere_AndAnEmptyCardGoes() => WpfApp.Run(true, () =>
    {
        using var pc = new Pc(IntelPc());
        var start = pc.Saved;
        Edit(pc, e =>
        {
            var gpu = Labels(pc.Of(Gpu));
            e.Hold(e.Handle(Cooler, pc.Of(Cooler).Entries.Single(x => x.Id.Contains("coolant", StringComparison.Ordinal)).Label), e.On(Gpu, gpu[0], 0.2, 0.2));
            Assert.Equal((Visibility.Visible, Visibility.Visible), (e.Part<Border>("ReadingCard").Visibility, e.Part<Border>("ReadingMark").Visibility));
            e.Canvas.DropReading();
            WpfApp.Settle();
            Assert.Equal(gpu.Length + 1, pc.Of(Gpu).Entries.Count);
            Assert.Contains("Coolant", Labels(pc.Of(Gpu))[0], StringComparison.Ordinal);
            Assert.DoesNotContain(Labels(pc.Of(Cooler)), l => l.Contains("Coolant", StringComparison.Ordinal));
            Assert.Equal((Visibility.Collapsed, Visibility.Collapsed, Visibility.Collapsed), (e.Part<Border>("ReadingCard").Visibility, e.Part<Border>("ReadingMark").Visibility, e.Part<Border>("ReadingNote").Visibility));

            // The last one: the card itself goes, and doesn't come back by itself.
            var last = Assert.Single(pc.Of(Cooler).Entries);
            e.Drag(e.Handle(Cooler, last.Label), e.On(Gpu, gpu[0], 0.8, 0.8));
            Assert.DoesNotContain(Cooler, pc.Keys);
            Assert.Equal(gpu.Length + 2, pc.Of(Gpu).Entries.Count);
            pc.AMinuteLater();
            Assert.DoesNotContain(Cooler, pc.Keys);

            pc.Dashboards.UndoCommand.Execute(null);
            Assert.Contains(Cooler, pc.Keys);
            pc.Dashboards.UndoCommand.Execute(null);
            Assert.Equal(start, pc.Saved);
        });
    });

    [Fact]
    public void OntoTheFreeDashboard_ItIsATile_AndOnItsCardAgain() => WpfApp.Run(true, () =>
    {
        using var pc = new Pc(IntelPc());
        var (start, steps) = (pc.Saved, pc.Dashboards.UndoText);
        Edit(pc, e =>
        {
            var (count, row) = (pc.Dashboard.Tiles.Count, e.BottomRow + 1);
            var cpu = Labels(pc.Of(Cpu));
            e.Hold(e.Handle(Cpu, "Load"), e.FreeCell(5, row));
            Assert.Equal(Visibility.Visible, e.Part<Border>("DropPlace").Visibility);
            e.Canvas.DropReading();
            WpfApp.Settle();
            var made = Assert.Single(pc.Dashboard.Tiles, t => t.Spec.Only is not null);
            Assert.Equal((count + 1, Cpu), (pc.Dashboard.Tiles.Count, made.Spec.Hardware));
            Assert.InRange(made.Row, 1, row - 1); // closed up
            Assert.InRange(5, made.Col, made.Col + made.ColSpan - 1);
            Assert.Equal("Load", made.Devices!.Title);
            Assert.NotEmpty(made.Devices.KindText);
            Assert.DoesNotContain("Load", Labels(pc.Of(Cpu)));

            // By itself it is the tile that moves, with the size the user gave it.
            pc.Dashboard.CommitLayout(made, made.Cells with { ColSpan = 6, RowSpan = 6 });
            WpfApp.Settle();
            e.Drag(e.Handle(made, "Load"), e.FreeCell(8, e.BottomRow));
            Assert.Equal((count + 1, 6, 6), (pc.Dashboard.Tiles.Count, made.ColSpan, made.RowSpan));
            Assert.InRange(8, made.Col, made.Col + 5);

            e.Drag(e.Handle(made, "Load"), e.On(Cpu, cpu[0], 0.2));
            Assert.Equal(count, pc.Dashboard.Tiles.Count);
            Assert.Equal(["Load", .. cpu.Where(l => l != "Load")], Labels(pc.Of(Cpu)));
            for (var i = 0; i < 4; i++)
            {
                pc.Dashboards.UndoCommand.Execute(null);
            }

            Assert.Equal(start, pc.Saved);
            Assert.Equal(steps, pc.Dashboards.UndoText);
        });
    });

    [Fact]
    public void AHeading_TakesItsSectionToAnotherCard_AndOntoTheFreeDashboard() => WpfApp.Run(true, () =>
    {
        using var pc = new Pc(IntelPc());
        var (start, steps) = (pc.Saved, pc.Dashboards.UndoText);
        Edit(pc, e =>
        {
            var gpu = Labels(pc.Of(Gpu));
            var handle = e.Handle(DeviceCards.BoardKey, "Voltages");
            var items = e.Canvas.HandlesOf(pc.Tile(DeviceCards.BoardKey))!.Items!;
            e.Hold(handle, e.On(Gpu, gpu[0], 0.2));
            Assert.Equal(["#voltages", .. pc.Of(DeviceCards.BoardKey).Entries.Where(x => x.Label is "+12V" or "+5V").Select(x => x.Id)],
                pc.Of(DeviceCards.BoardKey).Entries.Where(x => items.ElementOf(x.Id)!.Opacity < 1).Select(x => x.Id)); // all of it is faint
            e.Canvas.DropReading();
            WpfApp.Settle();
            Assert.Equal(gpu.Length + 3, pc.Of(Gpu).Entries.Count);
            Assert.Equal("Voltages", pc.Of(Gpu).Entries[0].Label);
            Assert.DoesNotContain("Voltages", Labels(pc.Of(DeviceCards.BoardKey)));
            pc.Dashboards.UndoCommand.Execute(null);
            Assert.Equal(start, pc.Saved);

            var row = e.BottomRow;
            e.Drag(e.Handle(DeviceCards.BoardKey, "Voltages"), e.FreeCell(1, row));
            var made = Assert.Single(pc.Dashboard.Tiles, t => t.Spec.Only is not null);
            Assert.Equal(("Voltages", 2), (made.Devices!.Title, made.Devices.Entries.Count));

            // Its own arrow key: past the whole section above.
            e.Canvas.ReadingKey(e.Handle(DeviceCards.BoardKey, "Fans and pump"), Key.Up, ModifierKeys.None);
            Assert.Equal("Fans and pump", Labels(pc.Of(DeviceCards.BoardKey))[0]);
            pc.Dashboards.UndoCommand.Execute(null);
            pc.Dashboards.UndoCommand.Execute(null);
            Assert.Equal((start, steps), (pc.Saved, pc.Dashboards.UndoText));
        });
    });

    /// <summary>The tiles close up, so what is dropped at the end of a scrolled dashboard can land out of sight: the frame is seen all the same, and then the tile.</summary>
    [Fact]
    public void ATileThatLandsOutOfSight_IsShown() => WpfApp.Run(true, () =>
    {
        using var pc = new Pc(IntelPc());
        Edit(pc, e =>
        {
            var scroller = e.Part<ScrollViewer>("Scroller");
            Rect Seen(FrameworkElement part) => Rect.Intersect(new Rect(part.TranslatePoint(default, scroller), part.RenderSize), new Rect(scroller.RenderSize));
            var handle = e.Handle(Cpu, "Load");
            scroller.ScrollToEnd();
            e.Canvas.UpdateLayout();
            e.Hold(handle, e.FreeCell(5, e.BottomRow + 4));
            e.Canvas.UpdateLayout();
            Assert.True(Seen(e.Part<Border>("DropPlace")) is { IsEmpty: false, Height: > 20 });
            e.Canvas.DropReading();
            WpfApp.Settle();
            WpfApp.Settle();
            var made = Assert.Single(pc.Dashboard.Tiles, t => t.Spec.Only is not null);
            Assert.True(Seen(e.Handle(made, "Load")) is { IsEmpty: false, Height: > 20 }, $"{made.Cells}, {scroller.VerticalOffset}");
        }, height: 300);
    });

    /// <summary>A reading that shows up during a drag would move along unseen: with the heading above it, or with the tile that had only the dragged one.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void OneMoreReading_InWhatIsDragged_EndsTheDrag(bool isHeading) => WpfApp.Run(true, () =>
    {
        using var pc = new Pc(IntelPc());
        Edit(pc, e =>
        {
            var board = pc.Tile(DeviceCards.BoardKey);
            if (!isHeading)
            {
                foreach (var other in pc.Of(DeviceCards.BoardKey).Entries.Where(x => x.Sensor is not null && x.Label != "System Fan #1").ToList())
                {
                    pc.Dashboard.HideReading(board, other);
                }
            }

            var saved = pc.Saved;
            var fans = pc.Of(DeviceCards.BoardKey).Entries.First(x => x.Id == "#fans").Label;
            e.Hold(e.Handle(DeviceCards.BoardKey, isHeading ? fans : "System Fan #1"), e.FreeCell(5, e.BottomRow + 1));
            Assert.True(e.Canvas.IsReadingHeld);
            pc.Change(Chip + "/fan/system-fan-#3", 700);
            pc.AMinuteLater();
            pc.AMinuteLater();
            Assert.Contains("System Fan #3", Labels(pc.Of(DeviceCards.BoardKey)));
            Assert.Equal(!isHeading, e.Canvas.IsReadingHeld); // the one below a heading isn't alone: it goes by itself
            e.Canvas.CancelReading();
            Assert.Equal(saved, pc.Saved);

            // The only one of its card.
            var tile = pc.Dashboard.SeparateReading(board, pc.Reading(DeviceCards.BoardKey, "System Fan #1").Id, 5, 90)!;
            WpfApp.Settle();
            saved = pc.Saved;
            e.Hold(e.Handle(tile, tile.Devices!.Entries[0].Label), e.FreeCell(1, e.BottomRow + 1));
            tile.Spec.Rows = [Chip + "/fan/pump-fan"]; // as if another one had come back
            tile.Devices.Refresh();
            Assert.False(e.Canvas.IsReadingHeld);
        });
    });

    [Fact]
    public void TheCorner_ResizesInSteps_LiveAndAsOneStep() => WpfApp.Run(true, () =>
    {
        using var pc = new Pc(IntelPc());
        var (start, steps) = (pc.Saved, pc.Dashboards.UndoText);
        Edit(pc, e =>
        {
            var tile = pc.Tile(Cpu);
            var rows = tile.RowSpan;
            var handle = e.Handle(Cpu, "Load");
            var corner = e.On(handle, 1, 1);
            e.Hold(handle, corner + new Vector(60, 80), onGrip: true);
            e.Canvas.UpdateLayout();
            Assert.Equal(new CardSize(6, 2), pc.Reading(Cpu, "Load").Item.Size); // live
            Assert.Equal(ReadingBoxLook.Large, ((ReadingBox)e.Canvas.HandlesOf(tile)!.Items!.ElementOf(pc.Reading(Cpu, "Load").Id)!).Look);
            Assert.Equal("Load: 50 % wide, large", e.Part<TextBlock>("ReadingNoteText").Text);
            Assert.Equal(start, pc.Saved);
            Assert.True(tile.RowSpan > rows);
            Assert.DoesNotContain(pc.Dashboard.Tiles, t => t != tile && t.Cells.Overlaps(tile.Cells)); // what is below has given way already
            var shown = pc.Dashboard.Tiles.Select(t => t.Cells).ToList();
            e.Canvas.DropReading();
            WpfApp.Settle();
            Assert.Equal(shown, pc.Dashboard.Tiles.Select(t => t.Cells));
            Assert.Equal("6x2", Assert.Single(tile.Spec.ReadingSizes!).Value);
            Assert.True(tile.Spec.RowSpan > rows);
            Assert.Equal("Undo: resize Load", pc.Dashboards.UndoText);
            pc.Dashboards.UndoCommand.Execute(null);
            Assert.Equal(start, pc.Saved);
            Assert.Equal(steps, pc.Dashboards.UndoText);

            // A corner that comes back, or was only touched, is no change.
            handle = e.Handle(Cpu, "Load");
            corner = e.On(handle, 1, 1);
            e.Hold(handle, corner + new Vector(60, 80), onGrip: true);
            e.Canvas.DragReadingTo(corner);
            e.Canvas.DropReading();
            Assert.Equal(start, pc.Saved);
            Assert.Null(pc.Reading(Cpu, "Load").Item.Size);
            Assert.False(e.Handle(DeviceCards.BoardKey, "Voltages").IsOnGrip(new Point(e.Handle(DeviceCards.BoardKey, "Voltages").ActualWidth - 1, 40)));
        });
    });

    [Theory]
    [InlineData("escape")]
    [InlineData("capture")]
    [InlineData("sensors")]
    [InlineData("sensors gone")]
    [InlineData("undo")]
    [InlineData("done")]
    [InlineData("gone")]
    [InlineData("other dashboard")]
    public void ADragThatIsBrokenOff_LeavesEverythingAsItWas(string how) => WpfApp.Run(true, () =>
    {
        using var pc = new Pc(IntelPc());
        Edit(pc, e =>
        {
            string Places() => string.Join(' ', pc.Dashboard.Tiles.Select(t => t.Cells));
            pc.Dashboard.MoveItem(pc.Tile(Drive), pc.Of(Drive).Entries[0].Id, null); // something to undo
            foreach (var onGrip in (bool[])[false, true])
            {
                e.Canvas.DataContext = pc.Dashboard;
                pc.Dashboards.IsEditing = true;
                WpfApp.Settle();
                var (saved, places, labels) = (pc.Saved, Places(), Labels(pc.Of(Cpu)));
                var handle = e.Handle(Cpu, "Load");
                var drawn = e.Canvas.HandlesOf(pc.Tile(Cpu))!.Items!.ElementOf(handle.Entry.Id)!;
                e.Hold(handle, onGrip ? e.On(handle, 1, 1) + new Vector(60, 80) : e.On(Gpu, "Temperature"), onGrip);
                Assert.True(e.Canvas.IsReadingHeld);
                Assert.Equal(onGrip ? 1 : 0.3, drawn.Opacity);
                switch (how)
                {
                    case "escape":
                        Assert.True(e.Canvas.KeyWhileDragging(Key.Tab)); // the focus stays
                        var elsewhere = All<Button>(e.Canvas).First(b => b.Name == "Surface" && b.DataContext != pc.Tile(Cpu));
                        elsewhere.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(elsewhere)!, 0, Key.Escape) { RoutedEvent = Keyboard.PreviewKeyDownEvent });
                        break;
                    case "capture":
                        handle.RaiseEvent(new MouseEventArgs(Mouse.PrimaryDevice, 0) { RoutedEvent = Mouse.LostMouseCaptureEvent });
                        break;
                    case "sensors":
                        pc.Find(IntelPc());
                        break;
                    case "sensors gone":
                        pc.Find(IntelPc(drive: false));
                        break;
                    case "undo":
                        pc.Dashboards.UndoCommand.Execute(null);
                        (saved, places) = (pc.Saved, Places());
                        break;
                    case "gone":
                        e.Canvas.RaiseEvent(new RoutedEventArgs(FrameworkElement.UnloadedEvent)); // another page
                        break;
                    case "done":
                        pc.Dashboards.IsEditing = false;
                        break;
                    default:
                        e.Canvas.DataContext = null;
                        break;
                }

                Assert.False(e.Canvas.IsReadingHeld);
                e.Canvas.DropReading(); // the button comes up later
                WpfApp.Settle();
                Assert.Equal((saved, places), (pc.Saved, Places()));
                Assert.Equal(labels, Labels(pc.Of(Cpu)));
                Assert.Null(pc.Reading(Cpu, "Load").Item.Size);
                Assert.Equal(1, drawn.Opacity);
                Assert.All((string[])["ReadingCard", "ReadingMark", "ReadingNote", "DropPlace"], p => Assert.Equal(Visibility.Collapsed, e.Part<Border>(p).Visibility));
                if (how == "undo")
                {
                    pc.Dashboards.RedoCommand.Execute(null);
                }
            }
        });
    });

    /// <summary>The whole tile is still dragged by its title, and Escape lets go of it too.</summary>
    [Fact]
    public void Escape_EndsTheDragOfATileToo() => WpfApp.Run(true, () =>
    {
        using var pc = new Pc(IntelPc());
        Edit(pc, e =>
        {
            var saved = pc.Saved;
            var surface = All<Button>(e.Canvas).First(b => b.Name == "Surface" && b.DataContext == pc.Tile(Cpu));
            var title = e.On(Cpu, "Temperature", 0.5, 0) - new Vector(0, 20);
            Assert.Same(surface, Hit(title));
            Assert.IsType<ReadingHandle>(Hit(e.On(Cpu, "Temperature")));
            surface.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left) { RoutedEvent = UIElement.PreviewMouseLeftButtonDownEvent });
            Assert.Equal(Visibility.Visible, e.Part<Border>("DropPlace").Visibility);
            e.Canvas.UpdateLayout();
            var backing = Assert.Single(All<Border>(e.Canvas), b => b.Name == "Backing");
            Assert.Equal((pc.Tile(Cpu), surface.ActualWidth, surface.ActualHeight), (backing.DataContext, backing.ActualWidth, backing.ActualHeight)); // as far as its frame
            Assert.True(e.Canvas.ReadingKey(e.Handle(Cpu, "Load"), Key.Right, ModifierKeys.None)); // no reading moves meanwhile
            Assert.False(pc.Dashboard.HasUnsavedNudges);
            surface.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(surface)!, 0, Key.Escape) { RoutedEvent = Keyboard.PreviewKeyDownEvent });
            Assert.Equal(Visibility.Collapsed, e.Part<Border>("DropPlace").Visibility);
            Assert.DoesNotContain(All<Border>(e.Canvas), b => b.Name == "Backing");
            Assert.Equal(saved, pc.Saved);

            DependencyObject? Hit(Point at)
            {
                var hit = e.Canvas.InputHitTest(e.Grid.TranslatePoint(at, e.Canvas)) as DependencyObject;
                while (hit is not null and not Button and not ReadingHandle)
                {
                    hit = System.Windows.Media.VisualTreeHelper.GetParent(hit);
                }

                return hit;
            }
        });
    });

    /// <summary>New readings every second are no reason to stop.</summary>
    [Fact]
    public void NewValues_DontBreakADragOff() => WpfApp.Run(true, () =>
    {
        using var pc = new Pc(IntelPc());
        Edit(pc, e =>
        {
            e.Hold(e.Handle(Cpu, "Load"), e.On(Gpu, "Temperature"));
            pc.Read();
            Assert.True(e.Canvas.IsReadingHeld);

            // Nor is a card that looks for its rows again, also when it finds one more; the drop still goes where the mark is.
            pc.Change(Chip + "/fan/system-fan-#3", 700);
            pc.AMinuteLater();
            pc.AMinuteLater();
            Assert.Contains("System Fan #3", Labels(pc.Of(DeviceCards.BoardKey)));
            Assert.True(e.Canvas.IsReadingHeld);
            e.Canvas.DropReading();
            Assert.Contains(pc.Of(Gpu).Entries, x => x.Id.StartsWith(Cpu, StringComparison.Ordinal));
        });
    });

    [Fact]
    public void TheArrows_MoveAndResize() => WpfApp.Run(true, () =>
    {
        using var pc = new Pc(IntelPc());
        var start = pc.Saved;
        Edit(pc, e =>
        {
            var before = Labels(pc.Of(Cpu)).ToList();
            var at = before.IndexOf("Load");
            var handle = e.Handle(Cpu, "Load");
            Assert.True(e.Canvas.ReadingKey(handle, Key.Right, ModifierKeys.None));
            Assert.Equal(at + 1, Labels(pc.Of(Cpu)).ToList().IndexOf("Load"));
            Assert.Equal($"Load: {at + 2} of {before.Count}", e.Part<TextBlock>("ReadingNoteText").Text);
            e.Canvas.ReadingKey(handle, Key.Left, ModifierKeys.None);
            e.Canvas.ReadingKey(handle, Key.Up, ModifierKeys.None);
            Assert.Equal(at - 1, Labels(pc.Of(Cpu)).ToList().IndexOf("Load"));
            for (var i = 0; i < before.Count + 3; i++)
            {
                e.Canvas.ReadingKey(handle, Key.Down, ModifierKeys.None);
            }

            Assert.Equal("Load", Labels(pc.Of(Cpu))[^1]);
            Assert.Equal(start, pc.Saved); // shortly after the last press
            pc.Dashboard.SaveNudges();
            Assert.NotEqual(start, pc.Saved);
            pc.Dashboards.UndoCommand.Execute(null);
            Assert.Equal(before, Labels(pc.Of(Cpu)));

            handle = e.Handle(Cpu, "Load");
            e.Canvas.ReadingKey(handle, Key.Right, ModifierKeys.Shift);
            Assert.Equal(new CardSize(6, 1), pc.Reading(Cpu, "Load").Item.Size);
            e.Canvas.ReadingKey(handle, Key.Down, ModifierKeys.Shift);
            Assert.Equal(new CardSize(6, 2), pc.Reading(Cpu, "Load").Item.Size);
            Assert.Equal("Load: 50 % wide, large", e.Part<TextBlock>("ReadingNoteText").Text);
            pc.Dashboards.UndoCommand.Execute(null);
            Assert.Equal(start, pc.Saved);

            Assert.False(e.Canvas.ReadingKey(e.Handle(Cpu, "Load"), Key.Right, ModifierKeys.Control));
            Assert.False(e.Canvas.ReadingKey(e.Handle(Cpu, "Load"), Key.Escape, ModifierKeys.None)); // the page's
        });
    });

    [Fact]
    public void AScreenReader_KnowsWhatEachHandleIs() => WpfApp.Run(true, () =>
    {
        using var pc = new Pc(IntelPc());
        Edit(pc, e =>
        {
            var peer = UIElementAutomationPeer.CreatePeerForElement(e.Handle(Cpu, "Load"));
            Assert.StartsWith($"Load, {pc.Of(Cpu).Title}, ", peer.GetName(), StringComparison.Ordinal);
            Assert.Contains("resize", peer.GetHelpText(), StringComparison.Ordinal);
            Assert.True(peer.IsKeyboardFocusable());
            Assert.DoesNotContain("resize", UIElementAutomationPeer.CreatePeerForElement(e.Handle(DeviceCards.BoardKey, "Voltages")).GetHelpText(), StringComparison.Ordinal);
            var tabs = All<ReadingHandle>(e.Canvas.HandlesOf(pc.Tile(Cpu))!).OrderBy(h => h.TabIndex).Select(h => h.Entry.Label);
            Assert.Equal(Labels(pc.Of(Cpu)), tabs);
            Assert.Equal(KeyboardNavigationMode.Local, KeyboardNavigation.GetTabNavigation(e.Canvas.HandlesOf(pc.Tile(Cpu))!)); // not through all cards at once
        });
    });

    /// <summary>The chosen tile lies over the others, which used to make it the last one for Tab.</summary>
    [Fact]
    public void Tab_GoesOnToTheNextTile() => WpfApp.Run(true, () =>
    {
        using var pc = new Pc(IntelPc());
        Edit(pc, e =>
        {
            foreach (var (tile, next) in pc.Dashboard.Tiles.Zip(pc.Dashboard.Tiles.Skip(1)))
            {
                Assert.True(All<Button>(e.Canvas).First(b => b.Name == "Surface" && b.DataContext == tile).Focus());
                e.Canvas.UpdateLayout();
                Assert.True(All<Button>(e.Canvas).Last(b => b.Content as string == "Remove tile" && b.DataContext == tile).MoveFocus(new TraversalRequest(FocusNavigationDirection.Next)));
                Assert.Same(next, ((FrameworkElement)Keyboard.FocusedElement).DataContext);
            }
        });
    });

    /// <summary>In the first row there is no room above a tile, and below is the next card's title.</summary>
    [Fact]
    public void TheButtonsOfTheChosenTile_CoverNoOtherCard() => WpfApp.Run(true, () =>
    {
        using var pc = new Pc(IntelPc());
        Edit(pc, e =>
        {
            var surface = All<Button>(e.Canvas).First(b => b.Name == "Surface" && b.DataContext == pc.Tile(Gpu));
            surface.Focus();
            e.Canvas.UpdateLayout();
            var row = Assert.Single(All<Grid>(e.Canvas), g => g is { Name: "ToolRow", IsVisible: true });
            var (tools, tile) = (new Rect(row.TranslatePoint(default, surface), row.RenderSize), new Rect(surface.RenderSize));
            Assert.True(tile.Contains(tools), $"{tools} in {tile}");
            Assert.True(tools.Right < tile.Right - 24 || tools.Bottom < tile.Bottom - 24, $"{tools} over the corner of {tile}");
            var last = e.Canvas.HandlesOf(pc.Tile(Gpu))!.HandleOf(pc.Of(Gpu).Entries[^1].Id)!;
            Assert.True(tools.Top >= last.TranslatePoint(new Point(0, last.ActualHeight), surface).Y - 1, $"{tools} over a reading");
        });
    });

    /// <summary>Outside edit mode there is nothing to drag with, nor in the dashboard's own window, which can't be edited; other tiles have no handles.</summary>
    [Fact]
    public void WithoutEditing_NothingMoves() => WpfApp.Run(true, () =>
    {
        using var pc = new Pc(IntelPc());
        pc.Dashboard.Document.Tiles.Add(new TileSpec { Type = WidgetType.Clock, Row = 60 });
        pc.Dashboard.Rebuild();
        var start = pc.Saved;
        Edit(pc, e =>
        {
            Assert.Equal(pc.All.Count, All<ReadingHandles>(e.Canvas).Count(h => All<ReadingHandle>(h).Count > 0));
            var (handle, to) = (e.Handle(Cpu, "Load"), e.On(Gpu, "Temperature"));
            pc.Dashboards.IsEditing = false;
            WpfApp.Settle();
            e.Canvas.UpdateLayout();
            Assert.Empty(All<ReadingHandles>(e.Canvas));
            Assert.False(e.Canvas.PressReading(handle, default, onGrip: false));
            e.Canvas.DragReadingTo(to);
            e.Canvas.DropReading();
            Assert.False(e.Canvas.ReadingKey(handle, Key.Right, ModifierKeys.None));
            Assert.Equal(start, pc.Saved);
        });

        pc.Dashboards.IsEditing = true;
        WpfApp.Show(() => new DashboardCanvas { DataContext = pc.Dashboard, IsEditable = false }, 1090, 900, view => Assert.Empty(All<ReadingHandles>(view)));
    });

    [Fact]
    public void TheClassicLook_StaysAsItWas() => WpfApp.Run(false, () =>
    {
        using var pc = new Pc(IntelPc());
        Edit(pc, e => Assert.Empty(All<ReadingHandles>(e.Canvas)));
    });

    /// <summary>A card higher than its tile: what is cut off can't be hit, and the card ends where the tile does.</summary>
    [Fact]
    public void ACutOffCard_TakesDropsOnlyWhereItIsSeen() => WpfApp.Run(true, () =>
    {
        using var pc = new Pc(IntelPc());
        Edit(pc, e =>
        {
            // The highest card alone on top, everything else far below.
            foreach (var other in pc.Dashboard.Tiles.Where(t => t != pc.Tile(Cpu)).ToList())
            {
                pc.Dashboard.CommitLayout(other, other.Cells with { Row = other.Row + 40 });
            }

            pc.Dashboard.CommitLayout(pc.Tile(Cpu), pc.Tile(Cpu).Cells with { RowSpan = 5 });
            WpfApp.Settle();
            e.Canvas.UpdateLayout();
            var count = pc.Dashboard.Tiles.Count;
            e.Drag(e.Handle(Cpu, "Load"), e.FreeCell(pc.Tile(Cpu).Col + 1, 7)); // below the tile, where cores would go on
            Assert.Equal(count + 1, pc.Dashboard.Tiles.Count);
            Assert.Equal(5, pc.Tile(Cpu).RowSpan);
        });
    });

    /// <summary>The card itself gets no wheel while editing: its handles scroll it, and near its edge a drag does.</summary>
    [Fact]
    public void ACutOffCard_ScrollsWhileEditing() => WpfApp.Run(true, () =>
    {
        using var pc = new Pc(IntelPc());
        Edit(pc, e =>
        {
            var tile = pc.Tile(Cpu);
            pc.Dashboard.CommitLayout(tile, tile.Cells with { RowSpan = 5 });
            WpfApp.Settle();
            var handle = e.Handle(Cpu, "Load");
            var scroller = e.Canvas.HandlesOf(tile)!.Scroller!;
            bool Wheel(int delta)
            {
                var wheel = new MouseWheelEventArgs(Mouse.PrimaryDevice, 0, delta) { RoutedEvent = UIElement.MouseWheelEvent };
                handle.RaiseEvent(wheel);
                e.Canvas.UpdateLayout();
                return wheel.Handled && scroller.VerticalOffset > 0;
            }

            Assert.True(Wheel(-120));
            Assert.Equal(e.On(handle).Y, e.Canvas.HandlesOf(tile)!.Items!.ElementOf(handle.Entry.Id)!.TranslatePoint(new Point(0, handle.ActualHeight / 2), e.Grid).Y, 0.5); // it goes along
            for (var i = 0; i < 100; i++)
            {
                Wheel(-120);
            }

            Assert.Equal(scroller.ScrollableHeight, scroller.VerticalOffset, 0.5);
            Assert.False(e.Canvas.HandlesOf(tile)!.ScrollBy(48)); // then the page
            Assert.True(e.Canvas.ScrollCardAt(new Point(100, 10)));
            Assert.False(e.Canvas.ScrollCardAt(new Point(100, 120)));
            Assert.False(e.Canvas.ScrollCardAt(e.On(Gpu, "Temperature")));
        });
    });

    /// <summary>The colors above the tiles are drawn at the same scale as they are: exactly as large as fits, with no need to scroll.</summary>
    [Fact]
    public void FitToHeight_CountsTheLegendAtItsScale() => WpfApp.Run(true, () =>
    {
        using var pc = new Pc(IntelPc());
        WpfApp.Show(() =>
        {
            var canvas = new DashboardCanvas { DataContext = pc.Dashboard, IsEditable = false };
            canvas.SetContentSize(true, 1);
            return canvas;
        }, 1090, 760, view =>
        {
            var canvas = (DashboardCanvas)view;
            canvas.SetContentSize(true, 1);
            canvas.UpdateLayout();
            var scroller = (ScrollViewer)canvas.FindName("Scroller");
            Assert.InRange(canvas.EffectiveScale, 0.71, 0.99);
            Assert.True(scroller.ScrollableHeight < 1, $"{canvas.EffectiveScale}: {scroller.ScrollableHeight}");
            var free = scroller.ViewportHeight - ((FrameworkElement)scroller.Content).DesiredSize.Height;
            Assert.InRange(free, 0, 8);
        });
    });

    [Fact]
    public void TheMenu_MakesATileOfAReading() => WpfApp.Run(true, () =>
    {
        using var pc = new Pc(IntelPc());
        var count = pc.Dashboard.Tiles.Count;
        Choose(Menu(pc, Cpu, pc.Reading(Cpu, "Load")), "Make a separate tile");
        var made = Assert.Single(pc.Dashboard.Tiles, t => t.Spec.Only is not null);
        Assert.Equal(count + 1, pc.Dashboard.Tiles.Count);
        Assert.DoesNotContain(pc.Dashboard.Tiles, t => t != made && t.Cells.Overlaps(made.Cells));
        Assert.DoesNotContain(DeviceCardMenu.Items(pc.Dashboard, made, made.Devices!.Entries[0]).OfType<MenuItem>(), i => (string)i.Header == "Make a separate tile");
    });
}
