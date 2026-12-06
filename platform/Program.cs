using Platform.Auth;
using Platform.Events;
using Platform.Startup;
using Platform.Tracing;

// Platform API: the product. MCP over HTTP, one tool, partner rules enforced in code (no LLM in the core).
// Step 2: skeleton + stub recommendations behind real token validation.

// Dev helper: `dotnet Platform.dll mint-token sub=... scope=...` prints a locally signed test token (see Auth/DevKeys.cs).
if (args.FirstOrDefault() == "mint-token")
{
    var cfg = new ConfigurationBuilder().AddJsonFile("appsettings.json").AddEnvironmentVariables().Build();
    return DevKeys.RunCli(args.Skip(1).ToArray(), cfg.GetSection("Auth").Get<AuthOptions>() ?? new AuthOptions());
}

// The weekly events job: `dotnet Platform.dll refresh-events [options]` (see Events/Harvest/HarvestCli.cs). Run by hand in the demo; a scheduled job in production.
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
app.MapMcp("/mcp").RequireAuthorization(ServiceRegistration.ReadPolicy);   // token + scope required on every MCP call

app.MapTrace();                         // Tracing/TraceEndpoint.cs  /trace/take (only if Trace:Enabled)

app.Run();
return 0;
