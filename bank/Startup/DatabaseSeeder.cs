using Bank.Data;
using Microsoft.AspNetCore.Identity;
using OpenIddict.Abstractions;
using static OpenIddict.Abstractions.OpenIddictConstants;

namespace Bank.Startup;

public static class DatabaseSeeder
{
    // Alice and Bob have fixed ids so the platform's and the member-data service's demo data match them.
    public const string AliceId = "11111111-1111-1111-1111-111111111111";
    public const string BobId = "22222222-2222-2222-2222-222222222222";   // matches the member-data service

    /// <summary>Creates the schema if needed, the OAuth clients and scope, and the two demo members.</summary>
    public static async Task SeedDatabaseAsync(this WebApplication app)
    {
        using var scope = app.Services.CreateScope();

        // No migrations in the demo: the schema is created if missing.
        scope.ServiceProvider.GetRequiredService<BankDb>().Database.EnsureCreated();

        await SeedOAuthAsync(scope.ServiceProvider, app.Configuration);

        var users = scope.ServiceProvider.GetRequiredService<UserManager<IdentityUser>>();
        await SeedUserAsync(users, AliceId, "alice@bank.test", app.Configuration["Bank:AlicePassword"] ?? "alice-demo-pass1");
        await SeedUserAsync(users, BobId, "bob@bank.test", app.Configuration["Bank:BobPassword"] ?? "bob-demo-pass1");
    }

    private static async Task SeedUserAsync(UserManager<IdentityUser> users, string id, string email, string password)
    {
        if (await users.FindByIdAsync(id) is not null) return;
        var result = await users.CreateAsync(new IdentityUser { Id = id, UserName = email, Email = email }, password);
        if (!result.Succeeded)
            throw new Exception($"Seeding {email} failed: " + string.Join("; ", result.Errors.Select(e => e.Code)));
    }

    /// <summary>The scope the platform requires, a test client for the no-AI test scripts, and the travel portal's client.</summary>
    private static async Task SeedOAuthAsync(IServiceProvider sp, IConfiguration config)
    {
        var scopes = sp.GetRequiredService<IOpenIddictScopeManager>();
        if (await scopes.FindByNameAsync(TokenServer.ApiAudienceScope) is null)
            await scopes.CreateAsync(new OpenIddictScopeDescriptor
            {
                Name = TokenServer.ApiAudienceScope,
                DisplayName = "Get travel recommendations",
                Resources = { "travel-api" },          // becomes the access token's "aud": the platform only accepts tokens addressed to it
            });

        var apps = sp.GetRequiredService<IOpenIddictApplicationManager>();
        // The test client exists for the no-AI test scripts (Bank:TestClient); the cloud deployment turns it off.
        if (config.GetValue("Bank:TestClient", true) && await apps.FindByClientIdAsync("test-cli") is null)
            await apps.CreateAsync(new OpenIddictApplicationDescriptor
            {
                ClientId = "test-cli",
                DisplayName = "Test CLI (used by the test scripts)",
                ClientType = ClientTypes.Public,       // no secret: PKCE is what protects the code exchange
                ConsentType = ConsentTypes.Implicit,   // first-party: no consent screen
                RedirectUris = { new Uri("http://127.0.0.1/callback") },
                PostLogoutRedirectUris = { new Uri("http://127.0.0.1/") },
                Permissions =
                {
                    Permissions.Endpoints.Authorization, Permissions.Endpoints.Token, Permissions.Endpoints.EndSession,
                    Permissions.GrantTypes.AuthorizationCode, Permissions.GrantTypes.RefreshToken,
                    Permissions.ResponseTypes.Code,
                    Permissions.Scopes.Email, Permissions.Scopes.Profile,
                    Permissions.Prefixes.Scope + Scopes.OpenId, Permissions.Prefixes.Scope + Scopes.OfflineAccess,
                    Permissions.Prefixes.Scope + TokenServer.ApiAudienceScope,
                },
                Requirements = { Requirements.Features.ProofKeyForCodeExchange },
            });

        // The travel portal: a server-side web app, so it also has a secret. Registered only where it is configured.
        var portal = config["Bank:PortalUrl"];
        var secret = config["Bank:PortalClientSecret"];
        if (portal is null || secret is null) return;
        var travelPortal = new OpenIddictApplicationDescriptor
        {
            ClientId = "travel-portal",
            ClientSecret = secret,
            DisplayName = "Member Travel",
            ClientType = ClientTypes.Confidential,
            ConsentType = ConsentTypes.Implicit,
            RedirectUris = { new Uri(new Uri(portal), "signin-oidc") },
            PostLogoutRedirectUris = { new Uri(new Uri(portal), "signout-callback-oidc") },
            Permissions =
            {
                Permissions.Endpoints.Authorization, Permissions.Endpoints.Token, Permissions.Endpoints.EndSession,
                Permissions.GrantTypes.AuthorizationCode, Permissions.GrantTypes.RefreshToken,
                Permissions.ResponseTypes.Code,
                Permissions.Scopes.Email,
                Permissions.Prefixes.Scope + Scopes.OpenId, Permissions.Prefixes.Scope + Scopes.OfflineAccess,
                Permissions.Prefixes.Scope + TokenServer.ApiAudienceScope,
            },
            Requirements = { Requirements.Features.ProofKeyForCodeExchange },
        };
        if (TestMembers.Enabled(config)) travelPortal.Permissions.Add(Permissions.Prefixes.GrantType + TestMembers.GrantType);

        // Update an existing registration too, so turning the setting off (or on) takes effect on a database that already has the client.
        if (await apps.FindByClientIdAsync("travel-portal") is { } existing) await apps.UpdateAsync(existing, travelPortal);
        else await apps.CreateAsync(travelPortal);
    }
}
