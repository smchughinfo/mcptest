using Bank.Endpoints;
using Bank.Startup;

// Pretend bank: ASP.NET Core Identity + SQLite.
// Step 1 only: sign-up, login, account page. Token issuing (OpenIddict) comes later,
// when we connect this to the platform API.

var builder = WebApplication.CreateBuilder(args);
builder.AddBankServices();          // Startup/ServiceRegistration.cs

var app = builder.Build();
await app.SeedDatabaseAsync();      // Startup/DatabaseSeeder.cs

app.UseAuthentication();
app.UseAuthorization();
app.UseAntiforgery();

app.MapPublicEndpoints();           // Endpoints/PublicEndpoints.cs   /health, /
app.MapAuthEndpoints();             // Endpoints/AuthEndpoints.cs     /register, /login, /logout
app.MapAccountEndpoints();          // Endpoints/AccountEndpoints.cs  /account
app.MapOAuthEndpoints();            // Endpoints/OAuthEndpoints.cs    /connect/authorize, /connect/token, /connect/logout

app.Run();
