using Microsoft.EntityFrameworkCore;
using PartnerConfig.Data;
using PartnerConfig.Endpoints;
using PartnerConfig.Startup;

// Stand-in for the partner configuration service that, in the real company, is owned by someone else.
// Read-only by design: GET only. Its data changes by editing its own database, never through this API.

var builder = WebApplication.CreateBuilder(args);
var dbPath = builder.Configuration["PartnerConfig:DbPath"] ?? "partnerconfig.db";
builder.Services.AddDbContext<PartnerConfigDb>(o => o.UseSqlite($"Data Source={dbPath}"));

var app = builder.Build();
await app.SeedAsync();          // Startup/Seeder.cs
app.MapPartnerEndpoints();      // Endpoints/PartnerEndpoints.cs   /health, /partners/{partnerId}
app.Run();
