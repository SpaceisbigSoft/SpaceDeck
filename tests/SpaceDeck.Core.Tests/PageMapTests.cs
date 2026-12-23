using SpaceDeck.Core.Navigation;

namespace SpaceDeck.Core.Tests;

public class PageMapTests
{
    /// <summary>The classic menu's keys, as they were saved, sent by notifications and used by setup before 0.3.</summary>
    [Theory]
    [InlineData("overview", "overview", null)]
    [InlineData("sensors", "sensors", "sensors")]
    [InlineData("voltages", "sensors", "voltages")]
    [InlineData("fans", "sensors", "fans")]
    [InlineData("history", "history", "history")]
    [InlineData("recordings", "history", "recordings")]
    [InlineData("stability", "stability", null)]
    [InlineData("alerts", "alerts", null)]
    [InlineData("automation", "profiles", "automation")]
    [InlineData("settings", "settings", "settings")]
    [InlineData("diagnostics", "settings", "diagnostics")]
    [InlineData("about", "settings", "about")]
    public void AClassicPage_HasItsPlace_AndComesBackUnchanged(string key, string page, string? tab)
    {
        var place = PageMap.Find(key);
        Assert.Equal(new PagePlace(page, tab), place);
        Assert.Equal(key, PageMap.ToClassic(place!.Value));
        Assert.Equal(key, PageMap.KeyOf(place.Value));
    }

    [Theory]
    [InlineData("profiles", "profiles", "automation", "profiles/profiles")]
    [InlineData("screens", "cooler", "settings", "screens/cooler")]
    [InlineData("screens", null, "settings", "screens")]
    [InlineData("settings", "look", "settings", "settings/look")]
    [InlineData("settings", null, "settings", "settings")]
    [InlineData("sensors", null, "sensors", "sensors")]
    public void ANewPlace_HasAClosestClassicPage_AndIsRemembered(string page, string? tab, string classic, string saved)
    {
        var place = new PagePlace(page, tab);
        Assert.Equal(classic, PageMap.ToClassic(place));
        Assert.Equal(saved, PageMap.KeyOf(place));
        Assert.Equal(page, PageMap.Find(saved)!.Value.Page);
        if (tab is not null)
        {
            Assert.Equal(place, PageMap.Find(saved));
        }
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("nonsense")]
    [InlineData("nonsense/sensors")]
    public void AnUnknownKey_IsNoPlace(string? key) => Assert.Null(PageMap.Find(key));

    [Fact]
    public void ATabOfAnotherPage_CountsAsNone() =>
        Assert.Equal("history", PageMap.ToClassic(new PagePlace("history", "voltages")));

    [Fact]
    public void EveryPageOfTheMenu_CanBeOpenedByItsKey() =>
        Assert.All(PageMap.Pages, page => Assert.Equal(page, PageMap.Find(page)!.Value.Page));
}
