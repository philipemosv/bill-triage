using System.Text.Json;
using Dapper;
using Microsoft.Data.SqlClient;

namespace BillTriage.Api;

public sealed record ProposalView(
    int Id, int BillId, string Action, string Explanation, decimal? CreditAmount, string Model,
    int? InputTokens, int? OutputTokens, DateTime CreatedAt,
    string? Decision, string? DecidedBy, DateTime? DecidedAt);

public sealed record LedgerEntry(
    int Id, string IdempotencyKey, string EntryType, int UnitId, int BillId, int ProposalId,
    int DecisionId, decimal Amount, DateTime CreatedAt);

public sealed record ProposalDecisionRequest(string Decision, string DecidedBy, string? Note);

public enum DecisionOutcome { Recorded, ProposalNotFound, AlreadyDecided, Invalid }

public sealed record DecisionResult(
    DecisionOutcome Outcome, string? Error = null, int? DecisionId = null,
    LedgerEntry? LedgerEntry = null, bool LedgerAlreadyPosted = false);

// Proposals, human decisions and the append-only ledger. Only INSERT and SELECT here:
// the database denies UPDATE and DELETE on these tables to the API's identity.
public sealed class ApprovalsDb(BillsDb db, ILogger<ApprovalsDb> log)
{
    private const int UniqueViolation = 2627, UniqueIndexViolation = 2601;

    public async Task<int> SaveProposalAsync(TriageRun run, string model)
    {
        await using var conn = db.Open();
        return await conn.ExecuteScalarAsync<int>("""
            INSERT dbo.Proposals (BillId, Action, Explanation, EvidenceJson, CreditAmount, Model,
                                  ToolCallsJson, InputTokens, OutputTokens)
            OUTPUT INSERTED.Id
            VALUES (@BillId, @Action, @Explanation, @EvidenceJson, @CreditAmount, @Model,
                    @ToolCallsJson, @InputTokens, @OutputTokens)
            """, new
        {
            run.BillId, run.Proposal!.Action, run.Proposal.Explanation,
            EvidenceJson = JsonSerializer.Serialize(run.Proposal.Evidence),
            run.CreditAmount, Model = model,
            ToolCallsJson = JsonSerializer.Serialize(run.ToolCalls),
            InputTokens = (int?)run.InputTokens, OutputTokens = (int?)run.OutputTokens,
        });
    }

    public async Task<IReadOnlyList<ProposalView>> GetProposalsAsync(string status)
    {
        await using var conn = db.Open();
        var rows = await conn.QueryAsync<ProposalView>("""
            SELECT p.Id, p.BillId, p.Action, p.Explanation, p.CreditAmount, p.Model,
                   p.InputTokens, p.OutputTokens, p.CreatedAt, d.Decision, d.DecidedBy, d.DecidedAt
            FROM dbo.Proposals p
            LEFT JOIN dbo.Decisions d ON d.ProposalId = p.Id
            WHERE @status = 'all'
               OR (@status = 'pending' AND d.Id IS NULL)
               OR (@status = 'decided' AND d.Id IS NOT NULL)
            ORDER BY p.Id
            """, new { status });
        return rows.AsList();
    }

    public async Task<IReadOnlyList<LedgerEntry>> GetLedgerAsync()
    {
        await using var conn = db.Open();
        return (await conn.QueryAsync<LedgerEntry>("SELECT * FROM dbo.LedgerEntries ORDER BY Id")).AsList();
    }

    public async Task<DecisionResult> DecideAsync(int proposalId, ProposalDecisionRequest request)
    {
        var decision = request.Decision?.Trim().ToLowerInvariant();
        if (decision is not ("approve" or "reject"))
            return new(DecisionOutcome.Invalid, "decision must be 'approve' or 'reject'.");
        if (string.IsNullOrWhiteSpace(request.DecidedBy) || request.DecidedBy.Length > 100)
            return new(DecisionOutcome.Invalid, "decidedBy is required (max 100 characters).");
        if (request.Note?.Length > 500)
            return new(DecisionOutcome.Invalid, "note can have at most 500 characters.");

        await using var conn = db.Open();
        var proposal = await conn.QuerySingleOrDefaultAsync<(string Action, int BillId, decimal? CreditAmount)>(
            "SELECT Action, BillId, CreditAmount FROM dbo.Proposals WHERE Id = @proposalId", new { proposalId });
        if (proposal == default) return new(DecisionOutcome.ProposalNotFound);

        // Recompute the credit from current payments at the moment of approval.
        Bill? bill = null;
        decimal credit = 0;
        if (decision == "approve" && proposal.Action == "credit")
        {
            bill = (await db.GetBillAsync(proposal.BillId))!.Bill;
            credit = await db.GetOverpaidAmountAsync(bill);
            // The human approves the amount they were shown. If the payments changed since the
            // triage, that amount is stale: refuse, and the bill must be triaged again.
            if (credit != proposal.CreditAmount)
                return new(DecisionOutcome.Invalid,
                    $"The credit is now {credit:0.00}, not the {proposal.CreditAmount:0.00} proposed; triage the bill again.");
        }

        await conn.OpenAsync();
        await using var tx = await conn.BeginTransactionAsync();

        int decisionId;
        try
        {
            decisionId = await conn.ExecuteScalarAsync<int>("""
                INSERT dbo.Decisions (ProposalId, Decision, DecidedBy, Note)
                OUTPUT INSERTED.Id
                VALUES (@proposalId, @decision, @DecidedBy, @Note)
                """, new { proposalId, decision, request.DecidedBy, request.Note }, tx);
        }
        catch (SqlException ex) when (ex.Number is UniqueViolation or UniqueIndexViolation)
        {
            return new(DecisionOutcome.AlreadyDecided, "This proposal already has a decision.");
        }

        LedgerEntry? entry = null;
        var alreadyPosted = false;
        if (bill is not null)
        {
            // Idempotency key = the adjustment itself, not the request or the bill id.
            var key = $"credit:unit-{bill.UnitId}:{bill.Utility}:{bill.PeriodMonth:yyyy-MM}:{bill.InvoiceNumber}";
            try
            {
                entry = await conn.QuerySingleAsync<LedgerEntry>("""
                    INSERT dbo.LedgerEntries (IdempotencyKey, EntryType, UnitId, BillId, ProposalId, DecisionId, Amount)
                    OUTPUT INSERTED.*
                    VALUES (@key, 'credit', @UnitId, @BillId, @proposalId, @decisionId, @credit)
                    """, new { key, bill.UnitId, BillId = bill.Id, proposalId, decisionId, credit }, tx);
            }
            catch (SqlException ex) when (ex.Number is UniqueViolation or UniqueIndexViolation)
            {
                // Already credited (another proposal for a copy of the same invoice, or a retry).
                // The decision is still recorded; the existing entry is returned, nothing new is posted.
                alreadyPosted = true;
                entry = await conn.QuerySingleAsync<LedgerEntry>(
                    "SELECT * FROM dbo.LedgerEntries WHERE IdempotencyKey = @key", new { key }, tx);
            }
        }

        await tx.CommitAsync();
        log.LogInformation(
            "Decision {DecisionId} on proposal {ProposalId}: {Decision} by {DecidedBy}; ledger entry {EntryId} alreadyPosted={AlreadyPosted}",
            decisionId, proposalId, decision, request.DecidedBy, entry?.Id, alreadyPosted);
        return new(DecisionOutcome.Recorded, DecisionId: decisionId, LedgerEntry: entry, LedgerAlreadyPosted: alreadyPosted);
    }
}
