using System.Text;
using BillTriage.Api;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace BillTriage.Evals;

// Agent evals: run the real agent (real model, real Azure SQL, same DI as the API) on
// the planted cases, several times each, and grade every run in code: no model judges
// another model. They spend model credit, so they only run when asked:
//
//   RUN_EVALS=1 dotnet test --project tests/BillTriage.Evals
//
// Optional EVAL_REPEATS (default 3). Writes evals/results.md at the repository root.
// Runs call TriageAgent directly, so nothing is stored in Proposals.
public sealed class TriageEvals(WebApplicationFactory<Program> factory)
    : IClassFixture<WebApplicationFactory<Program>>
{
    // Accept: actions that count as correct. Credit: exact amount the code must compute.
    // NotFlagged: the rules do not flag the bill, so the agent must not run at all.
    private sealed record Case(string Name, int BillId, string[] Accept, decimal? Credit = null, bool NotFlagged = false);

    // Bill ids come from db/002_seed.sql (1-193) and db/006_eval_scenarios.sql (194-195) applied
    // to an empty database once; a failed and retried seed could shift them.
    private static readonly Case[] Cases =
    [
        new("Water spike, suspected leak (unit 102)", 180, ["hold"]),
        new("Duplicate paid twice, first copy (unit 201)", 181, ["credit"], Credit: 159.20m),
        new("Duplicate paid twice, second copy (unit 201)", 193, ["credit"], Credit: 159.20m),
        new("Vacant unit, minimum electricity tariff (unit 22)", 191, ["release"]),
        new("Vacant unit, minimum water tariff (unit 22)", 192, ["release"]),
        new("Regular bill matching a fee's amount (unit 202)", 183, ["release"]),
        new("Reconnection fee, same amount, own invoice (unit 202)", 194, ["release", "hold"]),
        new("Unpaid duplicate, original copy (unit 12)", 188, ["release", "hold"]),
        new("Unpaid duplicate, second copy (unit 12)", 195, ["hold"]),
        new("Normal bill, not flagged (unit 202 water)", 184, [], NotFlagged: true),
        new("Building-wide +20% electricity, not flagged (unit 21)", 189, [], NotFlagged: true),
    ];

    [Fact]
    public async Task Agent_meets_expectations_on_planted_cases()
    {
        Assert.SkipUnless(Environment.GetEnvironmentVariable("RUN_EVALS") == "1",
            "Agent evals call the real model; set RUN_EVALS=1 to run them.");
        var repeats = int.TryParse(Environment.GetEnvironmentVariable("EVAL_REPEATS"), out var r) ? r : 3;
        var ct = TestContext.Current.CancellationToken;

        var report = new StringBuilder()
            .AppendLine($"# Agent eval results — {DateTime.UtcNow:yyyy-MM-dd HH:mm} UTC")
            .AppendLine()
            .AppendLine($"Each case ran {repeats} times. A run passes when the answer is valid, the action is one of the")
            .AppendLine("accepted ones, a credit has the exact amount, and no tool call hit the budget. Unflagged bills pass when")
            .AppendLine("the agent does not run.")
            .AppendLine()
            .AppendLine("| Case | Bill | Accepted | Actions per run | Passed | Avg tools | Avg tokens in/out | Avg ms |")
            .AppendLine("|---|---|---|---|---|---|---|---|");

        var failures = new List<string>();
        int passedRuns = 0, totalRuns = 0;
        long tokensIn = 0, tokensOut = 0;
        foreach (var c in Cases)
        {
            var runs = new List<(TriageRun Run, bool Pass)>();
            for (var i = 0; i < (c.NotFlagged ? 1 : repeats); i++)
            {
                await using var scope = factory.Services.CreateAsyncScope();
                var agent = scope.ServiceProvider.GetRequiredService<TriageAgent>();
                var run = await agent.RunAsync(c.BillId, ct) ?? throw new InvalidOperationException($"Bill {c.BillId} not found.");
                var pass = Grade(c, run);
                runs.Add((run, pass));
                if (!pass)
                    failures.Add($"- Bill {c.BillId}, run {i + 1}: {Describe(run)}. " +
                                 (run.ValidationErrors.Count > 0 ? "Errors: " + string.Join(" ", run.ValidationErrors) + " " : "") +
                                 $"Explanation: {run.Proposal?.Explanation}");
                tokensIn += run.InputTokens ?? 0;
                tokensOut += run.OutputTokens ?? 0;
            }

            var passed = runs.Count(x => x.Pass);
            passedRuns += passed;
            totalRuns += runs.Count;
            var actions = string.Join(", ", runs.Select(x => Describe(x.Run) + (x.Pass ? "" : " ✗")));
            report.AppendLine($"| {c.Name} | {c.BillId} | {(c.NotFlagged ? "not flagged" : string.Join(" / ", c.Accept) + (c.Credit is { } a ? $" {a:0.00}" : ""))} " +
                              $"| {actions} | {passed}/{runs.Count} | {runs.Average(x => x.Run.ToolCalls.Count):0.0} " +
                              $"| {runs.Average(x => x.Run.InputTokens ?? 0):0} / {runs.Average(x => x.Run.OutputTokens ?? 0):0} " +
                              $"| {runs.Average(x => x.Run.DurationMs):0} |");
        }

        if (failures.Count > 0)
            report.AppendLine().AppendLine("## Failed runs").AppendLine().AppendLine(string.Join(Environment.NewLine, failures));
        report.AppendLine()
            .AppendLine($"**Total: {passedRuns}/{totalRuns} runs passed.** Tokens: {tokensIn} in, {tokensOut} out.");
        var path = Path.Combine(RepoRoot(), "evals", "results.md");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        await File.WriteAllTextAsync(path, report.ToString(), ct);
        TestContext.Current.TestOutputHelper?.WriteLine(report.ToString());

        Assert.True(passedRuns == totalRuns, $"{passedRuns}/{totalRuns} runs passed; see {path}.");
    }

    private static bool Grade(Case c, TriageRun run)
    {
        if (c.NotFlagged)
            return run.Flags.Count == 0 && run.Proposal is null && run.ToolCalls.Count == 0;
        return run.Valid
            && c.Accept.Contains(run.Proposal!.Action)
            && (c.Credit is null || run.CreditAmount == c.Credit)
            && !run.ToolCalls.Any(t => t.Error == "Tool call limit reached.");
    }

    private static string Describe(TriageRun run) =>
        run.Proposal is null ? (run.Flags.Count == 0 ? "not flagged" : "no answer")
        : !run.Valid ? $"invalid {run.Proposal.Action}"
        : run.CreditAmount is { } amount ? $"credit {amount:0.00}"
        : run.Proposal.Action;

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "global.json")))
            dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("Repository root not found.");
    }
}
