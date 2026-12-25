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
}
