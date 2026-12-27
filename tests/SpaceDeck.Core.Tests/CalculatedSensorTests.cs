using SpaceDeck.Core.Calculated;

namespace SpaceDeck.Core.Tests;

public class CalculatedSensorTests
{
    [Theory]
    [InlineData(CalcOperation.Sum, 60.0)]
    [InlineData(CalcOperation.Average, 20.0)]
    [InlineData(CalcOperation.Min, 10.0)]
    [InlineData(CalcOperation.Max, 30.0)]
    [InlineData(CalcOperation.Difference, -40.0)]
    public void Evaluate_Operations(CalcOperation op, double expected) =>
        Assert.Equal(expected, CalculatedSensor.Evaluate(op, [10.0, 20.0, 30.0]));

    [Fact]
    public void Evaluate_AppliesFactorAndOffset() =>
        Assert.Equal(25.0, CalculatedSensor.Evaluate(CalcOperation.Sum, [10.0, 2.0], factor: 2, offset: 1));

    [Fact]
    public void Evaluate_SkipsMissingInputs_ExceptForDifferenceAndSum()
    {
        Assert.Equal(15.0, CalculatedSensor.Evaluate(CalcOperation.Average, [10.0, null, 20.0, double.NaN]));
        Assert.Null(CalculatedSensor.Evaluate(CalcOperation.Difference, [10.0, null]));
        Assert.Null(CalculatedSensor.Evaluate(CalcOperation.Sum, [150.0, null])); // CPU + GPU power isn't 150 W because the card is silent
        Assert.Null(CalculatedSensor.Evaluate(CalcOperation.Sum, [150.0, double.NaN]));
        Assert.Null(CalculatedSensor.Evaluate(CalcOperation.Sum, [null, null]));
        Assert.Null(CalculatedSensor.Evaluate(CalcOperation.Sum, []));
    }

    [Fact]
    public void Ids_AreRecognized()
    {
        var calc = new CalculatedSensor();
        Assert.True(CalculatedSensor.IsCalculated(calc.SensorId));
        Assert.False(CalculatedSensor.IsCalculated("lhm:/cpu/0/temperature/0"));
        Assert.Equal(calc.Id, calc.Clone().Id);
    }

    [Fact]
    public void AColumn_HasAnotherId_WhenItsResultsWouldDiffer()
    {
        var column = new CalculatedColumn(CalcOperation.Sum, ["a", "b"], [1, 1], [0, 0]);
        Assert.Equal(column.StoredId(), (column with { Inputs = ["a", "b"] }).StoredId());
        CalculatedColumn[] others = [column with { Operation = CalcOperation.Max }, column with { Inputs = ["a", "c"] }, column with { Scales = [1, 1.5] }, column with { Offsets = [0, 1] }];
        Assert.Equal(5, others.Append(column).Select(c => c.StoredId()).Distinct().Count());
        Assert.Equal(24f, (column with { Scales = [1, 2] }).Evaluate(id => id == "a" ? 4 : 10));
        Assert.Null(column.Evaluate(id => id == "a" ? 4 : null));

        Assert.True(column.IsValid);
        CalculatedColumn[] bad = [column with { Inputs = [] }, column with { Inputs = null! }, column with { Inputs = ["a", null!] }, column with { Scales = [1] }, column with { Offsets = [0, double.NaN] }, column with { Operation = (CalcOperation)99 }];
        Assert.All(bad, c => Assert.False(c.IsValid));
    }

    [Theory]
    [InlineData(CalcOperation.Max, 60.0, 97.0, 97.0, 97.0, true)] // a held one may be higher by now
    [InlineData(CalcOperation.Max, 98.0, 97.0, 98.0, 97.0, true)]
    [InlineData(CalcOperation.Min, 60.0, 20.0, 20.0, 20.0, true)]
    [InlineData(CalcOperation.Sum, 60, 97, 157, null, true)]
    [InlineData(CalcOperation.Average, 60, 60, 60, null, true)]
    public void WithARepeatedInput(CalcOperation operation, double repeated, double read, double value, double? readNow, bool isRepeated)
    {
        var sensor = new CalculatedSensor { Operation = operation, Inputs = ["a", "b"] };
        Assert.Equal(new MarkedResult(value, readNow, isRepeated), sensor.Evaluate([repeated, read], [true, false]));
        Assert.Equal(readNow == value, sensor.Evaluate([repeated, read], [true, false]).IsRead); // a number to keep all the same
        Assert.Equal(new MarkedResult(value, null, false), sensor.Evaluate([repeated, read], [false, false]));
    }

    /// <summary>Highest of CPU and GPU: the processor's 99 is read every fourth second and held between, the card is live.</summary>
    [Theory]
    [InlineData(70)]
    [InlineData(85)] // past the warning by itself: that must not start the critical count over
    [InlineData(96)]
    public void AHeldInput_CanRaiseAnAlert_ButNotEndOne(double gpu)
    {
        var sensor = new CalculatedSensor { Operation = CalcOperation.Max, Inputs = ["cpu", "gpu"] };
        var rule = new SpaceDeck.Core.Alerts.AlertRule { WarningAbove = 80, CriticalAbove = 95 };
        var tracker = new SpaceDeck.Core.Alerts.AlertTracker("calc:max");
        void Feed(int second, double cpu, double card, bool isHeld)
        {
            var result = sensor.Evaluate([cpu, card], [isHeld, false]);
            _ = result.IsRepeated ? tracker.Repeat(rule, result.Value, second * 1000) : tracker.Update(rule, result.Value, second * 1000, 1000);
        }

        for (var i = 0; i < 3; i++)
        {
            Feed(i, 99, gpu, i % 4 != 0);
        }

        Assert.Equal(SpaceDeck.Core.Alerts.AlertLevel.Critical, tracker.Level);
        Feed(3, 70, 75, false);
        for (var i = 4; i < 60; i++)
        {
            Feed(i, 70, 75, true); // the card is live and the highest: the processor may be hot again
        }

        Assert.Equal(SpaceDeck.Core.Alerts.AlertLevel.Critical, tracker.Level);
    }

    [Theory]
    [InlineData(CalcOperation.Sum, true)]
    [InlineData(CalcOperation.Average, false)]
    [InlineData(CalcOperation.Max, false)]
    public void IsWithout_WhenNoResultCanCome(CalcOperation operation, bool withOneMissing)
    {
        var sensor = new CalculatedSensor { Operation = operation, Inputs = ["stick", "cpu"] };
        Assert.Equal(withOneMissing, sensor.IsWithout(i => i == "stick"));
        Assert.True(sensor.IsWithout(_ => true));
        Assert.False(sensor.IsWithout(_ => false));
    }
}
