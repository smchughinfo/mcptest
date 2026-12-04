using Microsoft.EntityFrameworkCore;
using MemberData.Data;
using MemberData.Endpoints;
using MemberData.Startup;

// Stand-in for the member data service that, in the real company, is owned by someone else.
// Read-only by design: GET only. Its data changes by editing its own database, never through this API.

var builder = WebApplication.CreateBuilder(args);
var dbPath = builder.Configuration["MemberData:DbPath"] ?? "memberdata.db";
builder.Services.AddDbContext<MemberDataDb>(o => o.UseSqlite($"Data Source={dbPath}"));

var app = builder.Build();
await app.SeedAsync();          // Startup/Seeder.cs
app.MapMemberEndpoints();       // Endpoints/MemberEndpoints.cs   /health, /members/{memberId}
app.Run();
