using System.Diagnostics;
using System.Text.Json;
using Microsoft.Extensions.AI;

namespace BillTriage.Api;

// What the model must return. Validated in code before anyone sees it as a proposal.
public sealed record TriageProposal(string Action, string Explanation, List<string> Evidence);

public sealed record ToolCallRecord(int Seq, string Tool, string Arguments, long DurationMs, bool Ok, string? Error);

public sealed record TriageRun(
    int BillId,
    IReadOnlyList<Flag> Flags,
    TriageProposal? Proposal,
    decimal? CreditAmount,
    IReadOnlyList<string> ValidationErrors,
    IReadOnlyList<ToolCallRecord> ToolCalls,
    long? InputTokens,
    long? OutputTokens,
    long DurationMs)
{
    public bool Valid => Proposal is not null && ValidationErrors.Count == 0;
}

public sealed class TriageAgent(IChatClient chat, AgentTools tools, BillsDb db, ILogger<TriageAgent> log)
{
    public const int MaxToolCalls = 8;
    public static readonly string[] AllowedActions = ["release", "hold", "credit"];

    private const string SystemPrompt = """
        You investigate utility bills (water, electricity) of residential buildings that an
        automatic rule has flagged. Use the tools to gather evidence, then propose exactly one
        action:
        - "release": the bill is correct and can be paid as is.
        - "hold": something needs checking with the provider before paying (for example a
          possible reading error or an unpaid duplicate copy).
        - "credit": the unit has already paid more than it owes (for example a duplicate that
          was paid twice), so a credit should be posted.
        Rules:
        - Only use numbers that the tools returned. Never compute or invent money amounts; the
          system computes any credit amount itself.
        - A flag is a suspicion, not a verdict. Repeated amounts can be legitimate (for example
          a minimum tariff), and a high bill can be correct (water really used).
        - A duplicate is the same invoice number billed twice. Bills with different invoice
          numbers are separate charges, even when the amounts match; judge each on its own.
        - Propose "credit" only when the tools show payments above the bill amount. A
          duplicate copy that has not been paid yet is "hold" (do not pay it), not "credit".
        - Your action applies only to the bill under review. Other bills you find (for example
          the other copy of a pair) get their own triage; do not hold this bill because of them.
        - Compare with the building and look at past case notes when they can change the answer.
        - You may call at most 8 tools in total. Then answer.
        Final answer: a JSON object with "action" (one of release, hold, credit),
        "explanation" (2 to 4 sentences, plain English) and "evidence" (short facts from the
        tool results that support the action).
        """;

    public async Task<TriageRun?> RunAsync(int billId, CancellationToken ct)
    {
        var detail = await db.GetBillAsync(billId);
        if (detail is null) return null;
        var bill = detail.Bill;

        var flags = FlagRules.Evaluate(await db.GetAllBillsAsync(), bill.PeriodMonth)
            .Where(f => f.BillId == billId).ToList();

        // Nothing to investigate: answer without calling the model (and without spending tokens).
        if (flags.Count == 0)
            return new TriageRun(billId, flags, null, null, ["Bill has no flags; there is nothing to triage."], [], null, null, 0);

        // Not thread-safe on purpose: FunctionInvokingChatClient runs tool calls one at a time
        // (AllowConcurrentInvocation is false by default), which the call budget relies on.
        var calls = new List<ToolCallRecord>();
        var options = new ChatOptions
        {
            Tools =
            [
                Track(AIFunctionFactory.Create(tools.GetUnitHistory, "get_unit_history"), calls),
                Track(AIFunctionFactory.Create(tools.CompareWithBuilding, "compare_with_building"), calls),
                Track(AIFunctionFactory.Create(tools.GetBillsAndPayments, "get_bills_and_payments"), calls),
                Track(AIFunctionFactory.Create(tools.SearchCaseNotes, "search_case_notes"), calls),
            ],
        };

        List<ChatMessage> messages =
        [
            new(ChatRole.System, SystemPrompt),
            new(ChatRole.User, $"""
                Flagged bill:
                {JsonSerializer.Serialize(bill)}
                Flags raised by the rules:
                {JsonSerializer.Serialize(flags.Select(f => new { rule = f.Rule.ToString(), f.Details }))}
                Investigate and answer with the JSON object.
                """),
        ];

        var watch = Stopwatch.StartNew();
        // The provider supports JSON mode but not JSON-schema mode, so the schema goes in the prompt.
        var response = await chat.GetResponseAsync<TriageProposal>(messages, options, useJsonSchemaResponseFormat: false, ct);
        watch.Stop();

        var errors = new List<string>();
        response.TryGetResult(out var proposal);
        decimal? credit = null;

        if (proposal is null)
            errors.Add("The model did not return a valid JSON proposal.");
        else
        {
            proposal = proposal with { Action = proposal.Action?.Trim().ToLowerInvariant() ?? "" };
            if (!AllowedActions.Contains(proposal.Action))
                errors.Add($"Action '{proposal.Action}' is not one of: {string.Join(", ", AllowedActions)}.");
            if (string.IsNullOrWhiteSpace(proposal.Explanation))
                errors.Add("Explanation is empty.");
            else if (proposal.Explanation.Length > 2000)
                errors.Add("Explanation is longer than 2000 characters.");
            if (proposal.Action == "credit")
            {
                credit = await db.GetOverpaidAmountAsync(bill);
                if (credit <= 0) errors.Add("Credit proposed, but the payments show no overpayment for this bill.");
            }
        }

        var run = new TriageRun(billId, flags, proposal, credit, errors, calls,
            response.Usage?.InputTokenCount, response.Usage?.OutputTokenCount, watch.ElapsedMilliseconds);

        log.LogInformation(
            "Triage bill {BillId}: action={Action} valid={Valid} toolCalls={ToolCalls} inputTokens={InputTokens} outputTokens={OutputTokens} ms={Ms}",
            billId, proposal?.Action, run.Valid, calls.Count, run.InputTokens, run.OutputTokens, run.DurationMs);
        return run;
    }

    private AIFunction Track(AIFunction function, List<ToolCallRecord> calls) => new TrackedFunction(function, calls, log);

    // Wraps a tool to enforce the per-run call budget and log every call.
    private sealed class TrackedFunction(AIFunction inner, List<ToolCallRecord> calls, ILogger log)
        : DelegatingAIFunction(inner)
    {
        protected override async ValueTask<object?> InvokeCoreAsync(AIFunctionArguments arguments, CancellationToken ct)
        {
            var args = JsonSerializer.Serialize(arguments.ToDictionary(a => a.Key, a => a.Value));
            var seq = calls.Count + 1;

            if (calls.Count >= MaxToolCalls)
            {
                calls.Add(new ToolCallRecord(seq, Name, args, 0, false, "Tool call limit reached."));
                log.LogWarning("Tool call {Seq} {Tool} refused: limit {Max} reached", seq, Name, MaxToolCalls);
                return "Tool call limit reached. Give your final JSON answer now with the evidence you have.";
            }

            var watch = Stopwatch.StartNew();
            try
            {
                var result = await base.InvokeCoreAsync(arguments, ct);
                calls.Add(new ToolCallRecord(seq, Name, args, watch.ElapsedMilliseconds, true, null));
                log.LogInformation("Tool call {Seq} {Tool} {Args} ok in {Ms} ms", seq, Name, args, watch.ElapsedMilliseconds);
                return result;
            }
            catch (Exception ex)
            {
                calls.Add(new ToolCallRecord(seq, Name, args, watch.ElapsedMilliseconds, false, ex.Message));
                log.LogWarning(ex, "Tool call {Seq} {Tool} {Args} failed", seq, Name, args);
                throw;
            }
        }
    }
}
