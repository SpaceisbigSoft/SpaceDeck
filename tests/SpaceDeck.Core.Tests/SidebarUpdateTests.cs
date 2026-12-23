using SpaceDeck.Core.Dashboards;

namespace SpaceDeck.Core.Tests;

public sealed class SidebarUpdateTests
{
    private static readonly (string Kind, string? Hardware)[] Available = [("cpu", "c0"), ("gpu", "g0"), ("gpu", "g1"), ("memory", null)];

    private static TileSpec Section(string kind, string? hardware, int row) =>
        new() { Type = WidgetType.Section, Section = kind, Hardware = hardware, Row = row, RowSpan = 4 };

    [Fact]
    public void Entries_KeepTheUsersOrderAndAddNewOnesAtTheEnd()
    {
        var memory = Section("memory", null, 0);
        var gpu = Section("gpu", "g1", 4);
        var entries = SidebarUpdate.Entries([gpu, memory, new TileSpec { Type = WidgetType.Clock, Row = 8 }], Available);
        Assert.Equal([new SidebarEntry(memory, 3), new SidebarEntry(gpu, 2), new SidebarEntry(null, 0), new SidebarEntry(null, 1)], entries);
    }

    [Fact]
    public void Entries_KeepSectionsWhoseHardwareIsMissing()
    {
        var drives = Section("storage", null, 0);
        var oldCard = Section("gpu", "gone", 4);
        var entries = SidebarUpdate.Entries([drives, oldCard], Available);
        Assert.Equal(new SidebarEntry(drives, null), entries[0]);
        Assert.Equal(new SidebarEntry(oldCard, null), entries[1]); // not the other card's section
        Assert.Equal(6, entries.Count);
    }

    [Fact]
    public void Entries_ASectionWhoseCardWasReplaced_IsMissing()
    {
        var gpu = Section("gpu", "g0", 0); // another card has the id now
        var entries = SidebarUpdate.Entries([gpu], Available, isGone: t => t == gpu);
        Assert.Equal(new SidebarEntry(gpu, null), entries[0]);
        Assert.Contains(new SidebarEntry(null, 1), entries); // the new card is offered
    }

    [Fact]
    public void Entries_KeepASecondSectionOfTheSameHardware()
    {
        var first = Section("cpu", null, 0);
        var second = Section("cpu", "c0", 4);
        var entries = SidebarUpdate.Entries([first, second], Available);
        Assert.Equal([new SidebarEntry(first, 0), new SidebarEntry(second, 0)], entries.Take(2));
        Assert.Equal(5, entries.Count);
    }

    [Fact]
    public void Stack_PutsTilesUnderEachOther()
    {
        var tiles = SidebarUpdate.Stack([Section("cpu", null, 9), Section("gpu", null, 2)], 2);
        Assert.Equal([(0, 0, 2), (0, 4, 2)], tiles.Select(t => (t.Col, t.Row, t.ColSpan)));
    }
}
