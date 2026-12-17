using Dapper;
using Microsoft.Data.SqlClient;

namespace BillTriage.Api;

public sealed record Bill(
    int Id, int UnitId, string Utility, string Provider, string InvoiceNumber,
    DateTime PeriodMonth, decimal Consumption, string ConsumptionUnit,
    decimal Amount, DateTime DueDate, DateTime ReceivedAt);

public sealed record Payment(int Id, int BillId, DateTime PaidOn, decimal Amount);

public sealed record BillWithPayments(Bill Bill, IReadOnlyList<Payment> Payments);

// Plain SQL with Dapper: what runs in the database is exactly what is written here.
public sealed class BillsDb(IConfiguration config)
{
    public SqlConnection Open() => new(config.GetConnectionString("Sql"));

    public async Task<IReadOnlyList<Bill>> GetAllBillsAsync()
    {
        await using var db = Open();
        var bills = await db.QueryAsync<Bill>("""
            SELECT Id, UnitId, Utility, Provider, InvoiceNumber, PeriodMonth,
                   Consumption, ConsumptionUnit, Amount, DueDate, ReceivedAt
            FROM dbo.Bills
            """);
        return bills.AsList();
    }

    // Returns null when the unit does not exist, so the endpoint can answer 404.
    public async Task<IReadOnlyList<Bill>?> GetBillsForUnitAsync(int unitId)
    {
        await using var db = Open();
        await using var results = await db.QueryMultipleAsync("""
            SELECT COUNT(*) FROM dbo.Units WHERE Id = @unitId;

            SELECT Id, UnitId, Utility, Provider, InvoiceNumber, PeriodMonth,
                   Consumption, ConsumptionUnit, Amount, DueDate, ReceivedAt
            FROM dbo.Bills
            WHERE UnitId = @unitId
            ORDER BY PeriodMonth, Utility, Id;
            """, new { unitId });

        if (await results.ReadSingleAsync<int>() == 0) return null;
        return (await results.ReadAsync<Bill>()).AsList();
    }

    public async Task<BillWithPayments?> GetBillAsync(int id)
    {
        await using var db = Open();
        await using var results = await db.QueryMultipleAsync("""
            SELECT Id, UnitId, Utility, Provider, InvoiceNumber, PeriodMonth,
                   Consumption, ConsumptionUnit, Amount, DueDate, ReceivedAt
            FROM dbo.Bills
            WHERE Id = @id;

            SELECT Id, BillId, PaidOn, Amount
            FROM dbo.Payments
            WHERE BillId = @id
            ORDER BY PaidOn, Id;
            """, new { id });

        var bill = await results.ReadSingleOrDefaultAsync<Bill>();
        if (bill is null) return null;
        var payments = (await results.ReadAsync<Payment>()).AsList();
        return new BillWithPayments(bill, payments);
    }

    // Money math stays in C#: what was paid for this invoice beyond one bill amount.
    public async Task<decimal> GetOverpaidAmountAsync(Bill bill)
    {
        await using var conn = Open();
        var paid = await conn.ExecuteScalarAsync<decimal>("""
            SELECT COALESCE(SUM(p.Amount), 0)
            FROM dbo.Payments p JOIN dbo.Bills b ON b.Id = p.BillId
            WHERE b.UnitId = @UnitId AND b.Utility = @Utility
              AND b.PeriodMonth = @PeriodMonth AND b.InvoiceNumber = @InvoiceNumber
            """, new { bill.UnitId, bill.Utility, bill.PeriodMonth, bill.InvoiceNumber });
        return Math.Max(0, paid - bill.Amount);
    }
}
