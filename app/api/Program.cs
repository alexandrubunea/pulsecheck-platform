using app.api.Endpoints;

var builder = WebApplication.CreateBuilder(args);
var app = builder.Build();

// ---- Minimal API ---- \\

app.MapGroup("/api/targets").MapTargetsEndpoints();
app.MapGroup("/healthz").MapHealthzEndpoints();

// Returns the summary for the latest 24h period about latency and availability
app.MapGet("/api/status", () => "OK");

app.Run();
