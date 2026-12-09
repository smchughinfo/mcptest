using Platform.Auth;
using Platform.Events;
using Platform.Startup;
using Platform.Tracing;

// Platform API: the product. MCP over HTTP with three read-only tools (offers, local events, climate numbers), a valid bank token required
// on every call, and the partner's rules enforced in code (no LLM in the core).

// Test helper: `dotnet Platform.dll mint-token sub=... scope=...` prints a locally signed test token. Only works where Auth:TestKeyDir is set (see Auth/TestKeys.cs).
if (args.FirstOrDefault() == "mint-token")
{
    var cfg = new ConfigurationBuilder().AddJsonFile("appsettings.json").AddEnvironmentVariables().Build();
    return TestKeys.RunCli(args.Skip(1).ToArray(), cfg.GetSection("Auth").Get<AuthOptions>() ?? new AuthOptions());
}

// The weekly events job: `dotnet Platform.dll refresh-events [options]` (see Events/Harvest/HarvestCli.cs). In the demo it is run by hand (tools/refresh_events.sh); in production it would be a scheduled job.
if (args.FirstOrDefault() == "refresh-events")
    return await Platform.Events.Harvest.HarvestCli.RunAsync(args.Skip(1).ToArray(), Console.Out);

var builder = WebApplication.CreateBuilder(args);
builder.AddPlatformServices();          // Startup/ServiceRegistration.cs
builder.AddEventFiles();                // Events/EventStartup.cs

var app = builder.Build();
await app.SeedDatabaseAsync();          // Startup/DatabaseSeeder.cs
await app.ImportEventsAsync();          // Events/EventStartup.cs (fails soft)

app.WarmUpstreamsOnStart();             // Startup/WarmUp.cs

app.UseAuthentication();
app.UseAuthorization();

// Open to any origin so the landing page can tell when the app has woken up.
app.MapGet("/health", (HttpContext c) => { c.Response.Headers.AccessControlAllowOrigin = "*"; return Results.Ok(new { status = "ok" }); });
app.MapReadiness();                     // Startup/Readiness.cs   /ready
app.MapEventCoverage();                 // Startup/EventCoverageEndpoint.cs   /events/coverage: how far the event data reaches
app.MapMcp("/mcp").RequireAuthorization(ServiceRegistration.ReadPolicy);   // token + scope required on every MCP call

app.MapTrace();                         // Tracing/TraceEndpoint.cs  /trace/take (only if Trace:Enabled)

app.Run();
return 0;
