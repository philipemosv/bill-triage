var builder = WebApplication.CreateBuilder(args);

builder.Services.AddHealthChecks();

var app = builder.Build();

// Liveness endpoint for Container Apps probes and smoke tests. No auth, by design.
app.MapHealthChecks("/health");

app.Run();
