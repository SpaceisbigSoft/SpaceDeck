using SpaceDeck.Core.Alerts;
using SpaceDeck.Core.Protocol;

namespace SpaceDeck.Core.Tests;

public sealed class ValuesMailboxTests
{
    private static ValuesMessage Read(float? value, int catalog = 1, float? other = 1) => new(catalog, 0, 0, [value, other], [0, 0], [99, 99]);

    /// <param name="isLong">What the collector sends once the read is over 2 s late.</param>
    private static ValuesMessage Again(float value, bool isLong = false, int catalog = 1) =>
        new(catalog, 0, 0, [isLong ? null : value, 1], [0, 0], [99, 99], [value, null]);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AReadingNobodyTook_IsStillNewInTheMessageAfterIt(bool isLong)
    {
        var box = new ValuesMailbox();
        box.Put(Read(97));
        box.Put(Again(97, isLong));
        box.Put(Again(97, isLong));
        var taken = box.Take()!;
        Assert.Equal((97f, false, 97f), (taken.Shown(0), taken.IsRepeated(0), taken.ReadValues()[0]));
        Assert.Null(taken.Held);
        Assert.Null(box.Take());

        box.Put(Again(97, isLong)); // that one was delivered: now it is a repeat
        Assert.Equal((97f, true, null), (box.Peek().Shown(0), box.Peek().IsRepeated(0), box.Peek().ReadValues()[0]));
    }

    [Fact]
    public void OnlyWhatWasRead_IsNew()
    {
        Assert.True(Again(97).After(Read(null)).IsRepeated(0));
        Assert.True(Again(97).After(Again(97)).IsRepeated(0));
        Assert.True(Again(97).After(Read(97, catalog: 2)).IsRepeated(0)); // another sensor's place
        Assert.Null(Read(null).After(Read(97)).Shown(0)); // the sensor is gone now
        Assert.Equal(98, Read(98).After(Read(97)).Shown(0));
    }

    /// <summary>The review's measurement: reads of 1.5 s, each real message followed at once by its repeat.</summary>
    [Fact]
    public void ACriticalTemperature_RaisesItsAlert_ThoughEveryReadingIsOvertaken()
    {
        var box = new ValuesMailbox();
        var tracker = new AlertTracker("cpu");
        var rule = new AlertRule { CriticalAbove = 95 };
        for (var i = 0; i < 3; i++)
        {
            box.Put(Read(97 + i));
            box.Put(Again(97 + i));
            var values = box.Take()!;
            if (!values.IsRepeated(0))
            {
                tracker.Update(rule, values.Shown(0), i);
            }
        }

        Assert.Equal(AlertLevel.Critical, tracker.Level);
    }
}

file static class Peeking
{
    /// <summary>Takes it and puts it back.</summary>
    public static ValuesMessage Peek(this ValuesMailbox box)
    {
        var values = box.Take()!;
        box.Put(values);
        return values;
    }
}
