namespace BillTriage.Api.Tests;

public class FlagRulesTests
{
    private static readonly DateTime Nov = new(2026, 11, 1);
    private int _nextId = 1;

    // Seven months (May..Nov) of one unit's water bills with the given consumptions and amounts.
    private List<Bill> Series(int unitId, decimal[] consumption, decimal[] amount) =>
        consumption.Select((c, i) => new Bill(_nextId++, unitId, "water", "Fake Water", $"W-{i}-{unitId}",
            Nov.AddMonths(i - consumption.Length + 1), c, "m3", amount[i], Nov, Nov)).ToList();

    [Fact]
    public void Normal_series_raises_no_flag()
    {
        var bills = Series(1, [18, 19, 17, 18, 20, 18, 19], [270, 282, 257, 270, 295, 270, 282]);

        Assert.Empty(FlagRules.Evaluate(bills, Nov));
    }

    [Fact]
    public void Consumption_above_twice_the_average_is_high_consumption()
    {
        var bills = Series(1, [18, 18, 18, 18, 18, 18, 53], [270, 270.5m, 271, 271.5m, 272, 272.5m, 707]);

        var flag = Assert.Single(FlagRules.Evaluate(bills, Nov));
        Assert.Equal(FlagRule.HighConsumption, flag.Rule);
    }

    [Fact]
    public void Exactly_twice_the_average_is_not_flagged()
    {
        var bills = Series(1, [10, 10, 10, 10, 10, 10, 20], [1, 2, 3, 4, 5, 6, 7]);

        Assert.Empty(FlagRules.Evaluate(bills, Nov));
    }

    [Fact]
    public void Same_amount_twice_in_the_same_month_flags_both_copies()
    {
        var bills = Series(1, [18, 19, 17, 18, 20, 18, 19], [270, 282, 257, 270, 295, 270, 282]);
        var copy = bills[^1] with { Id = _nextId++ };
        bills.Add(copy);

        var flags = FlagRules.Evaluate(bills, Nov);

        Assert.Equal(2, flags.Count(f => f.Rule == FlagRule.PossibleDuplicate));
        Assert.Contains(flags, f => f.BillId == copy.Id);
    }

    [Fact]
    public void Same_amount_three_months_in_a_row_is_repeated_amount()
    {
        var bills = Series(1, [1, 1, 1, 1, 1, 1, 1], [170, 170, 170, 170, 170, 170, 170]);

        var flag = Assert.Single(FlagRules.Evaluate(bills, Nov));
        Assert.Equal(FlagRule.RepeatedAmount, flag.Rule);
    }
}
