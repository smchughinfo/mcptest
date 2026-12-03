using Bank.Data;
using Microsoft.AspNetCore.Identity;
using OpenIddict.Abstractions;
using static OpenIddict.Abstractions.OpenIddictConstants;

namespace Bank.Startup;

public static class DatabaseSeeder
{
    // Alice has a fixed id so the platform's demo data can match it later.
    public const string AliceId = "11111111-1111-1111-1111-111111111111";
    private const string AliceEmail = "alice@bank.test";

    /// <summary>Creates the schema if needed and makes sure Alice exists.</summary>
    public static async Task SeedDatabaseAsync(this WebApplication app)
    {
        using var scope = app.Services.CreateScope();

        // Demo shortcut: create the schema directly instead of using migrations.
        scope.ServiceProvider.GetRequiredService<BankDb>().Database.EnsureCreated();

        await SeedOAuthAsync(scope.ServiceProvider);

        var users = scope.ServiceProvider.GetRequiredService<UserManager<IdentityUser>>();
        if (await users.FindByIdAsync(AliceId) is not null) return;

        var alice = new IdentityUser { Id = AliceId, UserName = AliceEmail, Email = AliceEmail };
        var password = app.Configuration["Bank:AlicePassword"] ?? "alice-demo-pass1";
        var result = await users.CreateAsync(alice, password);
        if (!result.Succeeded)
            throw new Exception("Seeding Alice failed: " + string.Join("; ", result.Errors.Select(e => e.Code)));
    }

    /// <summary>The scope the platform requires, and a first-party test client (stands in for the portal until it exists).</summary>
    private static async Task SeedOAuthAsync(IServiceProvider sp)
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
        if (await apps.FindByClientIdAsync("test-cli") is null)
            await apps.CreateAsync(new OpenIddictApplicationDescriptor
            {
                ClientId = "test-cli",
                DisplayName = "Test CLI (stand-in for the portal)",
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
    }
}
