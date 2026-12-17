namespace BillTriage.Api;

public enum FlagRule { HighConsumption, PossibleDuplicate, RepeatedAmount }

public static class Months
{
    // Parses "yyyy-MM" with the invariant culture, so the server's culture cannot change the result.
    public static bool TryParse(string? text, out DateTime month) =>
        DateTime.TryParseExact(text, "yyyy-MM", System.Globalization.CultureInfo.InvariantCulture,
            System.Globalization.DateTimeStyles.None, out month);
}

public sealed record Flag(int BillId, int UnitId, string Utility, DateTime PeriodMonth, FlagRule Rule, string Details);

// Detection rules. Pure C#, no model and no database: they take bills and return flags,
// so they are deterministic and unit-testable.
public static class FlagRules
{
    public const decimal HighConsumptionFactor = 2.0m;
    public const int HistoryMonths = 6;
    public const int RepeatedAmountMonths = 3;

    public static IReadOnlyList<Flag> Evaluate(IReadOnlyList<Bill> bills, DateTime month)
    {
        var flags = new List<Flag>();

        foreach (var series in bills.GroupBy(b => (b.UnitId, b.Utility)))
        {
            var current = series.Where(b => b.PeriodMonth == month).OrderBy(b => b.Id).ToList();
            if (current.Count == 0) continue;
            var bill = current[0];

            // One bill per earlier month (ignoring copies) for the history-based rules.
            var history = series
                .Where(b => b.PeriodMonth < month)
                .GroupBy(b => b.PeriodMonth)
                .Select(g => g.OrderBy(b => b.Id).First())
                .OrderByDescending(b => b.PeriodMonth)
                .ToList();

            // Rule 1: consumption above 2x the average of the previous 6 months (all of them present).
            var window = history.Where(b => b.PeriodMonth >= month.AddMonths(-HistoryMonths)).ToList();
            if (window.Count == HistoryMonths)
            {
                var average = window.Average(b => b.Consumption);
                if (average > 0 && bill.Consumption > HighConsumptionFactor * average)
                    flags.Add(new Flag(bill.Id, bill.UnitId, bill.Utility, month, FlagRule.HighConsumption,
                        $"Consumption {bill.Consumption} {bill.ConsumptionUnit} is {bill.Consumption / average:0.00}x " +
                        $"the {HistoryMonths}-month average of {average:0.00} {bill.ConsumptionUnit}."));
            }

            // Rule 2: more than one bill for the same unit, utility and month with the same amount.
            foreach (var sameAmount in current.GroupBy(b => b.Amount).Where(g => g.Count() > 1))
                foreach (var copy in sameAmount)
                    flags.Add(new Flag(copy.Id, copy.UnitId, copy.Utility, month, FlagRule.PossibleDuplicate,
                        $"{sameAmount.Count()} bills for this unit, utility and month with amount {copy.Amount:0.00} " +
                        $"(bill ids {string.Join(", ", sameAmount.Select(b => b.Id))})."));

            // Rule 3: exactly the same amount for 3 months in a row (this month included).
            var lastMonths = history.Where(b => b.PeriodMonth >= month.AddMonths(-(RepeatedAmountMonths - 1)))
                .Prepend(bill).ToList();
            if (lastMonths.Count == RepeatedAmountMonths && lastMonths.All(b => b.Amount == bill.Amount))
                flags.Add(new Flag(bill.Id, bill.UnitId, bill.Utility, month, FlagRule.RepeatedAmount,
                    $"Amount {bill.Amount:0.00} is identical for {RepeatedAmountMonths} consecutive months."));
        }

        return flags.OrderBy(f => f.BillId).ThenBy(f => f.Rule).ToList();
    }
}
