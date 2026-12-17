using System.ComponentModel;
using Dapper;

namespace BillTriage.Api;

// The agent's four tools. All of them are read-only SELECTs; every number the model
// sees (averages, ratios, totals) is computed here in C#, not by the model.
public sealed class AgentTools(BillsDb db)
{
    [Description("Monthly history of one utility for one unit up to a given month, oldest first, with the " +
                 "average of the 6 months before that month and that month's ratio to the average.")]
    public async Task<object> GetUnitHistory(
        [Description("Unit id")] int unitId,
        [Description("'water' or 'electricity'")] string utility,
        [Description("Last month to include (usually the flagged bill's month), format yyyy-MM")] string untilMonth,
        [Description("How many months to return, 2 to 24")] int months = 12)
    {
        if (!Months.TryParse(untilMonth, out var until)) return new { error = "untilMonth must use the format yyyy-MM." };
        months = Math.Clamp(months, 2, 24);
        await using var conn = db.Open();
        var rows = (await conn.QueryAsync<(DateTime PeriodMonth, decimal Consumption, string ConsumptionUnit, decimal Amount)>("""
            SELECT TOP (@months) PeriodMonth, Consumption, ConsumptionUnit, Amount
            FROM (SELECT *, ROW_NUMBER() OVER (PARTITION BY PeriodMonth ORDER BY Id) AS Copy
                  FROM dbo.Bills WHERE UnitId = @unitId AND Utility = @utility AND PeriodMonth <= @until) b
            WHERE Copy = 1
            ORDER BY PeriodMonth DESC
            """, new { unitId, utility, until, months })).Reverse().ToList();

        if (rows.Count == 0) return new { error = $"No {utility} bills for unit {unitId}." };

        var latest = rows[^1];
        var previous = rows.SkipLast(1).TakeLast(FlagRules.HistoryMonths).ToList();
        decimal? average = previous.Count > 0 ? Math.Round(previous.Average(r => r.Consumption), 2) : null;

        return new
        {
            unitId, utility, unit = latest.ConsumptionUnit,
            months = rows.Select(r => new { month = r.PeriodMonth.ToString("yyyy-MM"), r.Consumption, r.Amount }),
            previousAverageConsumption = average,
            latestToAverageRatio = average > 0 ? Math.Round(latest.Consumption / average.Value, 2) : (decimal?)null,
        };
    }

    [Description("Compares one bill's month-over-month consumption change with the other units of the same " +
                 "building for the same utility and month, to tell a unit problem from a building-wide change.")]
    public async Task<object> CompareWithBuilding([Description("Bill id")] int billId)
    {
        await using var conn = db.Open();
        var rows = (await conn.QueryAsync<(int UnitId, string Number, decimal Current, decimal? Previous)>("""
            WITH Target AS (
                SELECT b.UnitId, b.Utility, b.PeriodMonth, u.BuildingId
                FROM dbo.Bills b JOIN dbo.Units u ON u.Id = b.UnitId
                WHERE b.Id = @billId),
            Firsts AS (
                SELECT b.*, ROW_NUMBER() OVER (PARTITION BY b.UnitId, b.Utility, b.PeriodMonth ORDER BY b.Id) AS Copy
                FROM dbo.Bills b)
            SELECT u.Id, u.Number, cur.Consumption, prev.Consumption
            FROM Target t
            JOIN dbo.Units u ON u.BuildingId = t.BuildingId
            JOIN Firsts cur ON cur.UnitId = u.Id AND cur.Utility = t.Utility
                           AND cur.PeriodMonth = t.PeriodMonth AND cur.Copy = 1
            LEFT JOIN Firsts prev ON prev.UnitId = u.Id AND prev.Utility = t.Utility
                           AND prev.PeriodMonth = DATEADD(MONTH, -1, t.PeriodMonth) AND prev.Copy = 1
            ORDER BY u.Number
            """, new { billId })).ToList();

        if (rows.Count == 0) return new { error = $"Bill {billId} not found." };

        static decimal? ChangePct(decimal current, decimal? previous) =>
            previous > 0 ? Math.Round((current - previous.Value) / previous.Value * 100, 1) : null;

        var targetUnitId = await conn.ExecuteScalarAsync<int>("SELECT UnitId FROM dbo.Bills WHERE Id = @billId", new { billId });
        var units = rows.Select(r => new { r.UnitId, unit = r.Number, r.Current, r.Previous, changePct = ChangePct(r.Current, r.Previous) }).ToList();
        var others = units.Where(u => u.UnitId != targetUnitId && u.changePct is not null).ToList();

        return new
        {
            billId,
            thisUnit = units.Single(u => u.UnitId == targetUnitId),
            otherUnitsAverageChangePct = others.Count > 0 ? Math.Round(others.Average(u => u.changePct!.Value), 1) : (decimal?)null,
            units,
        };
    }

    [Description("Bills of one unit and utility between two months (inclusive), each with its payments and " +
                 "invoice number, plus totals billed and paid. Use it to check duplicates and double payments.")]
    public async Task<object> GetBillsAndPayments(
        [Description("Unit id")] int unitId,
        [Description("'water' or 'electricity'")] string utility,
        [Description("First month, format yyyy-MM")] string fromMonth,
        [Description("Last month, format yyyy-MM")] string toMonth)
    {
        if (!Months.TryParse(fromMonth, out var from) || !Months.TryParse(toMonth, out var to))
            return new { error = "Months must use the format yyyy-MM." };

        await using var conn = db.Open();
        var bills = (await conn.QueryAsync<Bill>("""
            SELECT Id, UnitId, Utility, Provider, InvoiceNumber, PeriodMonth,
                   Consumption, ConsumptionUnit, Amount, DueDate, ReceivedAt
            FROM dbo.Bills
            WHERE UnitId = @unitId AND Utility = @utility AND PeriodMonth BETWEEN @from AND @to
            ORDER BY PeriodMonth, Id
            """, new { unitId, utility, from, to })).ToList();
        var payments = (await conn.QueryAsync<Payment>("""
            SELECT p.Id, p.BillId, p.PaidOn, p.Amount
            FROM dbo.Payments p JOIN dbo.Bills b ON b.Id = p.BillId
            WHERE b.UnitId = @unitId AND b.Utility = @utility AND b.PeriodMonth BETWEEN @from AND @to
            """, new { unitId, utility, from, to })).ToLookup(p => p.BillId);

        return new
        {
            unitId, utility,
            bills = bills.Select(b => new
            {
                billId = b.Id, month = b.PeriodMonth.ToString("yyyy-MM"), b.InvoiceNumber, b.Amount,
                received = b.ReceivedAt.ToString("yyyy-MM-dd"),
                payments = payments[b.Id].Select(p => new { paidOn = p.PaidOn.ToString("yyyy-MM-dd"), p.Amount }),
            }),
            totalBilled = bills.Sum(b => b.Amount),
            totalPaid = bills.Sum(b => payments[b.Id].Sum(p => p.Amount)),
            invoiceNumbersSeenMoreThanOnce = bills.GroupBy(b => b.InvoiceNumber).Where(g => g.Count() > 1).Select(g => g.Key),
        };
    }

    [Description("Notes from past investigations of similar cases, with the resolution taken. " +
                 "Filter by utility and optionally by a keyword such as 'duplicate', 'leak' or 'minimum'.")]
    public async Task<object> SearchCaseNotes(
        [Description("'water' or 'electricity'")] string utility,
        [Description("Optional words to search for in the notes (full-text, word forms match)")] string? keyword = null)
    {
        await using var conn = db.Open();
        // With a keyword: full-text search (FREETEXT matches word forms such as
        // "leaking" -> "leak"), most relevant first. Without a keyword, or when nothing
        // matches (for example only stopwords): the latest notes.
        IEnumerable<(string Category, string Note, string Resolution, DateTime CreatedOn)> notes = [];
        if (!string.IsNullOrWhiteSpace(keyword))
            notes = await conn.QueryAsync<(string, string, string, DateTime)>("""
                SELECT TOP (5) n.Category, n.Note, n.Resolution, n.CreatedOn
                FROM FREETEXTTABLE(dbo.CaseNotes, (Category, Note), @keyword) ft
                JOIN dbo.CaseNotes n ON n.Id = ft.[KEY]
                WHERE n.Utility = @utility
                ORDER BY ft.RANK DESC, n.CreatedOn DESC
                """, new { utility, keyword });
        if (!notes.Any())
            notes = await conn.QueryAsync<(string, string, string, DateTime)>("""
                SELECT TOP (5) Category, Note, Resolution, CreatedOn
                FROM dbo.CaseNotes
                WHERE Utility = @utility
                ORDER BY CreatedOn DESC
                """, new { utility });

        return notes.Select(n => new { n.Category, n.Note, n.Resolution, created = n.CreatedOn.ToString("yyyy-MM-dd") });
    }
}
