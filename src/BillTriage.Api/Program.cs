using Azure.Monitor.OpenTelemetry.AspNetCore;
using System.ClientModel;
using System.Text.Json.Serialization;
using System.Threading.RateLimiting;
using BillTriage.Api;
using Microsoft.Extensions.AI;
using OpenAI;

var builder = WebApplication.CreateBuilder(args);
var config = builder.Configuration;

// Application Insights via OpenTelemetry: requests, SQL and HTTP calls, and ILogger logs
// (tool calls, token usage). Off when the connection string is not set (local runs, tests).
// Traffic is tiny, so keep everything: the distro default samples 5 traces/s and drops
// logs whose trace was not sampled.
if (!string.IsNullOrEmpty(config["APPLICATIONINSIGHTS_CONNECTION_STRING"]))
    builder.Services.AddOpenTelemetry().UseAzureMonitor(o =>
    {
        o.SamplingRatio = 1.0f;
        o.TracesPerSecond = null;
        o.EnableTraceBasedLogsSampler = false;
    });

builder.Services.AddHealthChecks();
builder.Services.ConfigureHttpJsonOptions(o => o.SerializerOptions.Converters.Add(new JsonStringEnumConverter()));
builder.Services.AddSingleton<BillsDb>();
builder.Services.AddSingleton<AgentTools>();
builder.Services.AddScoped<TriageAgent>();
builder.Services.AddSingleton<ApprovalsDb>();

// Model provider. Any OpenAI-compatible API (DeepSeek, OpenAI, ...) works by changing
// AI:Endpoint and AI:Model in configuration; AI:ApiKey is a secret set outside the repo.
// Another provider family only needs a different IChatClient on the next line.
builder.Services.AddChatClient(_ =>
        // Placeholder when unset: the triage endpoint answers 503 before using the client.
        new OpenAIClient(new ApiKeyCredential(config["AI:ApiKey"] is { Length: > 0 } key ? key : "not-configured"),
                new OpenAIClientOptions { Endpoint = new Uri(config["AI:Endpoint"]!) })
            .GetChatClient(config["AI:Model"]!)
            .AsIChatClient())
    .ConfigureOptions(o =>
    {
        // DeepSeek models think by default; with tool calls that needs reasoning_content sent
        // back on each turn, which the OpenAI adapter does not do. AI:DisableThinking turns it off
        // through a provider-specific field ({"thinking": {"type": "disabled"}}).
        if (config.GetValue("AI:DisableThinking", false))
            o.RawRepresentationFactory = _ =>
            {
                var raw = new OpenAI.Chat.ChatCompletionOptions();
#pragma warning disable SCME0001 // JsonPatch is marked experimental
                raw.Patch.Set("$.thinking"u8, BinaryData.FromString("""{"type":"disabled"}"""));
#pragma warning restore SCME0001
                return raw;
            };
    })
    .UseFunctionInvocation(configure: f => f.MaximumIterationsPerRequest = TriageAgent.MaxToolCalls + 2)
    .UseLogging();

// Rate limit the endpoints that call the model, so nobody can burn the credit: one shared
// limiter chaining a per-minute and a per-day window. In memory, per replica (max is 1).
builder.Services.AddRateLimiter(o =>
{
    o.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    o.AddPolicy("model", _ => RateLimitPartition.Get("model", _ => RateLimiter.CreateChained(
        new FixedWindowRateLimiter(new FixedWindowRateLimiterOptions
            { PermitLimit = config.GetValue("RateLimit:TriagePerMinute", 5), Window = TimeSpan.FromMinutes(1) }),
        new FixedWindowRateLimiter(new FixedWindowRateLimiterOptions
            { PermitLimit = config.GetValue("RateLimit:TriagePerDay", 50), Window = TimeSpan.FromDays(1) }))));
});

var app = builder.Build();

// Auth first, then rate limiting: unauthenticated requests never consume permits.
app.UseApiKeyAuth(config);
app.UseRateLimiter();

// Liveness endpoint for Container Apps probes and smoke tests. No auth, by design.
app.MapHealthChecks("/health");

app.MapGet("/units/{unitId:int}/bills", async (int unitId, BillsDb db) =>
    await db.GetBillsForUnitAsync(unitId) is { } bills ? Results.Ok(bills) : Results.NotFound());

app.MapGet("/bills/{id:int}", async (int id, BillsDb db) =>
    await db.GetBillAsync(id) is { } bill ? Results.Ok(bill) : Results.NotFound());

// Flags for one month (default: the latest month with bills). Rules only, no model.
app.MapGet("/flags", async (string? month, BillsDb db) =>
{
    var bills = await db.GetAllBillsAsync();
    if (bills.Count == 0) return Results.Ok(Array.Empty<Flag>());
    DateTime target;
    if (month is null) target = bills.Max(b => b.PeriodMonth);
    else if (!Months.TryParse(month, out target)) return Results.BadRequest("month must be yyyy-MM");
    return Results.Ok(FlagRules.Evaluate(bills, target));
});

// Runs the agent on one bill. The agent's tools only read; the endpoint stores the
// validated proposal so a human can decide on it. Nothing is executed here.
app.MapPost("/bills/{id:int}/triage", async (int id, TriageAgent agent, ApprovalsDb approvals, CancellationToken ct) =>
{
    if (string.IsNullOrEmpty(config["AI:ApiKey"]))
        return Results.Problem("Model API key is not configured on the server.", statusCode: 503);
    var run = await agent.RunAsync(id, ct);
    if (run is null) return Results.NotFound();
    if (run.Flags.Count == 0 || !run.Valid) return Results.UnprocessableEntity(run);
    // Only validated proposals are stored, so only they can be approved.
    var proposalId = await approvals.SaveProposalAsync(run, config["AI:Model"]!);
    return Results.Ok(new { proposalId, run });
}).RequireRateLimiting("model");

// Human in the loop: list proposals, then approve or reject each one exactly once.
app.MapGet("/proposals", async (string? status, ApprovalsDb approvals) =>
    status is null or "pending" or "decided" or "all"
        ? Results.Ok(await approvals.GetProposalsAsync(status ?? "pending"))
        : Results.BadRequest("status must be pending, decided or all"));

app.MapPost("/proposals/{id:int}/decision", async (int id, ProposalDecisionRequest request, ApprovalsDb approvals) =>
{
    var result = await approvals.DecideAsync(id, request);
    return result.Outcome switch
    {
        DecisionOutcome.Recorded => Results.Ok(result),
        DecisionOutcome.ProposalNotFound => Results.NotFound(),
        DecisionOutcome.AlreadyDecided => Results.Conflict(result),
        _ => Results.BadRequest(result),
    };
});

app.MapGet("/ledger", async (ApprovalsDb approvals) => await approvals.GetLedgerAsync());

app.Run();
