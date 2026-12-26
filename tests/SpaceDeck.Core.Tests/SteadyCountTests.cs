using SpaceDeck.Core.Alerts;
using SpaceDeck.Core.Layout;
using SpaceDeck.Core.Status;

namespace SpaceDeck.Core.Tests;

/// <summary>The Warnings tile and its panel as a model: the panel measures the shown rows, the tile then shows as many as it says.</summary>
public sealed class SteadyCountTests
{
    private const double Gap = 6;

    /// <summary>What the panel says by the rows that are shown: the tallest one counts for all.</summary>
    private static int Measured(double[] rows, int shown, double room) => SteadyCount.Whole(room, rows.Take(shown).Max(), Gap);

    /// <summary>How often the number of rows changes until it rests; <paramref name="most"/> = it doesn't.</summary>
    private static (int Changes, int Shown) Run(double[] rows, Func<int, double> room, Func<double, int, int> answer, int start = 3, int most = 200)
    {
        var fits = start;
        for (var changes = 0; changes < most; changes++)
        {
            var shown = Math.Min(fits, rows.Length);
            var height = room(shown);
            var next = answer(height, Measured(rows, shown, height));
            if (next == fits)
            {
                return (changes, shown);
            }

            fits = next;
        }

        return (most, 0);
    }

    [Fact]
    public void AShortAndALongSentence_ComeToRest()
    {
        double[] rows = [37, 56]; // two lines and three, in a tile of 4 x 3
        Assert.Equal(200, Run(rows, _ => 99, (_, fits) => fits).Changes); // the fault: as measured, without end

        var steady = new SteadyCount();
        Assert.Equal((1, 1), Run(rows, _ => 99, (height, fits) => steady.Next(320, height, "a b", fits)));
    }

    /// <summary>Any rows, also when the "and 1 more" button takes room from them or gives them some: it rests, and what is shown fits.</summary>
    [Fact]
    public void AnyRows_ComeToRest()
    {
        var random = new Random(1);
        for (var run = 0; run < 5000; run++)
        {
            var rows = Enumerable.Range(0, random.Next(1, 8)).Select(_ => 19.0 * random.Next(1, 5)).ToArray();
            double all = random.Next(30, 300);
            double button = random.Next(-20, 21);
            double Room(int shown) => shown < rows.Length ? all - button : all;
            var steady = new SteadyCount();
            var (changes, shown) = Run(rows, Room, (height, fits) => steady.Next(320, height, "rows", fits), random.Next(1, 9));
            Assert.InRange(changes, 0, 20);
            Assert.True(shown == 1 || Measured(rows, shown, Room(shown)) >= shown);
        }
    }

    /// <summary>The key follows the sentences, not the numbers in them; a sentence that got short makes room again.</summary>
    [Fact]
    public void ASentenceThatGotShort_MakesRoom_AndNewReadingsChangeNothing()
    {
        const string Long = "No coolant reading since 9:14 PM. The motherboard’s temperature header reads a different value, so the limit isn’t checked.";
        static StatusAlertRow Row(string id, string text) => new(id, AlertLevel.Warning, text, "", null, null);
        static string Key(params StatusAlertRow[] rows) => string.Join('\n', rows.Select(WarningTexts.LayoutKey));
        static double Height(string text) => 19 * (1 + (text.Length / 45));
        var steady = new SteadyCount();

        (int Changes, int Shown) Rest(string first, string second, int start) => Run([Height(first), Height(second)], _ => 80,
            (height, fits) => steady.Next(320, height, Key(Row("a", first), Row("b", second)), fits), start);

        var (changes, shown) = Rest("GPU core is 96 °C.", Long, 3);
        Assert.Equal(1, shown);
        Assert.InRange(changes, 1, 2);
        for (var degrees = 97; degrees < 130; degrees++)
        {
            Assert.Equal((0, 1), Rest($"GPU core is {degrees} °C.", Long, 1)); // the same rows: it stays at rest
        }

        Assert.Equal(2, Rest("GPU core is 99 °C.", "No coolant reading.", 1).Shown);
        Assert.NotEqual(Key(Row("a", "x")), Key(Row("a", "x") with { State = "Silenced until it clears" }));
    }

    [Fact]
    public void MoreFit_AfterOtherRowsOrInMoreRoom()
    {
        var steady = new SteadyCount();
        Assert.Equal(1, steady.Next(320, 99, "a b", 1));
        Assert.Equal(1, steady.Next(320, 99, "a b", 2));
        Assert.Equal(3, steady.Next(320, 160, "a b", 3)); // a taller tile
        Assert.Equal(1, steady.Next(320, 99, "a b", 1)); // as before
        Assert.Equal(1, steady.Next(320.3, 104, "a b", 2)); // nearly the same
        Assert.Equal(2, steady.Next(320, 99, "a", 2)); // the long one is over
        Assert.Equal(1, steady.Next(320, 99, "a", 1));
        steady.Forget(); // a smaller font
        Assert.Equal(2, steady.Next(320, 99, "a", 2));
    }
}
