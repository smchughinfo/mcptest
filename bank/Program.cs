using Bank.Endpoints;
using Bank.Startup;

// Pretend bank: sign-up, login and an account page (ASP.NET Core Identity + SQLite), and the OAuth 2.0 / OpenID Connect
// server (OpenIddict) that issues the signed tokens the platform checks.

var builder = WebApplication.CreateBuilder(args);
builder.AddBankServices();          // Startup/ServiceRegistration.cs

var app = builder.Build();
await app.SeedDatabaseAsync();      // Startup/DatabaseSeeder.cs

app.UseStaticFiles();               // wwwroot/bank.css
app.UseAuthentication();
app.UseAuthorization();
app.UseAntiforgery();

app.MapPublicEndpoints();           // Endpoints/PublicEndpoints.cs   /health, /
app.MapAuthEndpoints();             // Endpoints/AuthEndpoints.cs     /register, /login, /logout
app.MapAccountEndpoints();          // Endpoints/AccountEndpoints.cs  /account
app.MapOAuthEndpoints();            // Endpoints/OAuthEndpoints.cs    /connect/authorize, /connect/token, /connect/logout

app.Run();
