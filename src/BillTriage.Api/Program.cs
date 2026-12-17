using BillTriage.Api;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddHealthChecks();
builder.Services.AddSingleton<BillsDb>();

var app = builder.Build();

// Liveness endpoint for Container Apps probes and smoke tests. No auth, by design.
app.MapHealthChecks("/health");

// Everything else requires the X-Api-Key header.
var api = app.MapGroup("").AddEndpointFilter<ApiKeyFilter>();

api.MapGet("/units/{unitId:int}/bills", async (int unitId, BillsDb db) =>
    await db.GetBillsForUnitAsync(unitId) is { } bills ? Results.Ok(bills) : Results.NotFound());

api.MapGet("/bills/{id:int}", async (int id, BillsDb db) =>
    await db.GetBillAsync(id) is { } bill ? Results.Ok(bill) : Results.NotFound());

app.Run();
