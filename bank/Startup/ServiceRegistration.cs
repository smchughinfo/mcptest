using Bank.Data;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace Bank.Startup;

public static class ServiceRegistration
{
    /// <summary>Registers everything the app needs: database, Identity, cookies, auth, CSRF protection.</summary>
    public static void AddBankServices(this WebApplicationBuilder builder)
    {
        AddDatabase(builder);
        AddIdentity(builder.Services);
        builder.AddTokenServer();                     // Startup/TokenServer.cs: OAuth/OIDC (OpenIddict)
        builder.Services.AddAuthorization();
        builder.Services.AddAntiforgery();
        builder.Logging.AddFilter("Microsoft.EntityFrameworkCore", LogLevel.Warning); // keep SQL out of the logs
        // OpenIddict's dispatcher logs whole token requests at Information, including the PKCE code_verifier in clear
        // (it redacts only the code). No secrets in logs: keep that category at Warning. Request outcomes still show
        // in ASP.NET's own request log (status codes), so failed token requests remain visible.
        builder.Logging.AddFilter("OpenIddict.Server.OpenIddictServerDispatcher", LogLevel.Warning);
    }

    private static void AddDatabase(WebApplicationBuilder builder)
    {
        var dbPath = builder.Configuration["Bank:DbPath"] ?? "bank.db";
        builder.Services.AddDbContext<BankDb>(o =>
        {
            o.UseSqlite($"Data Source={dbPath}");
            o.UseOpenIddict();                        // OpenIddict stores its clients, scopes and tokens in this same database
        });
    }

    private static void AddIdentity(IServiceCollection services)
    {
        services.AddIdentity<IdentityUser, IdentityRole>(o =>
        {
            o.Password.RequiredLength = 8;
            o.Password.RequireNonAlphanumeric = false;
            o.Password.RequireUppercase = false;
            o.User.RequireUniqueEmail = true;
        })
        .AddEntityFrameworkStores<BankDb>();

        services.ConfigureApplicationCookie(o =>
        {
            o.LoginPath = "/login";
            o.Cookie.HttpOnly = true;
            o.Cookie.SameSite = SameSiteMode.Lax;
        });
    }
}
