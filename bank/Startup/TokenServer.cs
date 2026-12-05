using System.Security.Cryptography;
using Bank.Data;
using Microsoft.IdentityModel.Tokens;
using OpenIddict.Abstractions;
using static OpenIddict.Abstractions.OpenIddictConstants;

namespace Bank.Startup;

public static class TokenServer
{
    public const string ApiAudienceScope = "recommendations:read";   // scope the platform requires; its resource is "travel-api"

    /// <summary>
    /// Turns the bank into an OAuth 2.0 / OpenID Connect authorization server: authorization code flow + PKCE,
    /// refresh tokens, signed JWT access tokens. The platform validates those tokens; it never talks to us per request.
    /// </summary>
    public static void AddTokenServer(this WebApplicationBuilder builder)
    {
        // The public issuer URL, written into every token and the discovery document. It must be the address the
        // BROWSER uses, and it must not change between the browser's view and the containers' view of the bank.
        var issuer = builder.Configuration["Bank:Issuer"] ?? "http://localhost:5080";
        var keyDir = builder.Configuration["Bank:KeyDir"] ?? "keys";

        builder.Services.AddOpenIddict()
            .AddCore(o => o.UseEntityFrameworkCore().UseDbContext<BankDb>())
            .AddServer(o =>
            {
                o.SetIssuer(new Uri(issuer));
                o.SetAuthorizationEndpointUris("connect/authorize")
                 .SetTokenEndpointUris("connect/token")
                 .SetEndSessionEndpointUris("connect/logout");

                o.AllowAuthorizationCodeFlow().AllowRefreshTokenFlow();
                if (TestMembers.Enabled(builder.Configuration)) o.AllowCustomFlow(TestMembers.GrantType);   // test environment only
                o.RequireProofKeyForCodeExchange();                       // PKCE is mandatory for every client
                o.Configure(x => x.CodeChallengeMethods.Remove(CodeChallengeMethods.Plain));   // S256 only: 'plain' sends the secret unhashed
                o.RegisterScopes(Scopes.OpenId, Scopes.Profile, Scopes.Email, Scopes.OfflineAccess, ApiAudienceScope);

                o.SetAuthorizationCodeLifetime(TimeSpan.FromMinutes(1));
                o.SetAccessTokenLifetime(TimeSpan.FromMinutes(10));       // short-lived: a stolen token expires quickly
                o.SetIdentityTokenLifetime(TimeSpan.FromMinutes(5));
                o.SetRefreshTokenLifetime(TimeSpan.FromDays(1));

                // Keys live in the data volume (persisted across restarts, never in the repo).
                o.AddSigningKey(LoadSigningKey(keyDir));
                o.AddEncryptionKey(LoadEncryptionKey(keyDir));            // protects codes, refresh tokens and ID tokens' inner state
                o.DisableAccessTokenEncryption();                         // the platform must be able to read access tokens: sign, don't encrypt

                o.UseAspNetCore()
                 .EnableAuthorizationEndpointPassthrough()
                 .EnableTokenEndpointPassthrough()
                 .EnableEndSessionEndpointPassthrough();
                // DEMO ONLY: plain HTTP on the LAN. In the cloud the issuer is https (TLS ends at the ingress) and the check stays on.
                if (!issuer.StartsWith("https://")) o.UseAspNetCore().DisableTransportSecurityRequirement();
            });
    }

    private static RsaSecurityKey LoadSigningKey(string dir)
    {
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, "signing.pem");
        var rsa = RSA.Create(2048);
        if (File.Exists(path)) rsa.ImportFromPem(File.ReadAllText(path));
        else File.WriteAllText(path, rsa.ExportPkcs8PrivateKeyPem());
        // The id is derived from the key itself. A new key (the cloud demo makes one each time it wakes) therefore gets a new id,
        // which is what tells the platform to fetch the key set again instead of trusting its cached copy.
        var id = Base64UrlEncoder.Encode(SHA256.HashData(rsa.ExportSubjectPublicKeyInfo()))[..16];
        return new RsaSecurityKey(rsa) { KeyId = id };
    }

    private static SymmetricSecurityKey LoadEncryptionKey(string dir)
    {
        var path = Path.Combine(dir, "encryption.key");
        if (!File.Exists(path)) File.WriteAllBytes(path, RandomNumberGenerator.GetBytes(32));
        return new SymmetricSecurityKey(File.ReadAllBytes(path));
    }
}
