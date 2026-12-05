using System.Security.Claims;
using Bank.Startup;
using Microsoft.AspNetCore;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Identity;
using Microsoft.IdentityModel.Tokens;
using OpenIddict.Abstractions;
using OpenIddict.Server.AspNetCore;
using static OpenIddict.Abstractions.OpenIddictConstants;

namespace Bank.Endpoints;

/// <summary>The OAuth/OIDC endpoints. OpenIddict parses and validates each request; these handlers decide what to issue.</summary>
public static class OAuthEndpoints
{
    public static void MapOAuthEndpoints(this WebApplication app)
    {
        app.MapMethods("/connect/authorize", ["GET", "POST"], Authorize);   // steps 1-2: log the user in, hand back a one-time code
        app.MapPost("/connect/token", Exchange);                            // steps 3-4: redeem the code (or a refresh token) for tokens
        app.MapMethods("/connect/logout", ["GET", "POST"], Logout);
    }

    // ---- Authorize: the browser arrives here from the client ----
    private static async Task<IResult> Authorize(HttpContext c, IOpenIddictScopeManager scopes, UserManager<IdentityUser> users)
    {
        var request = c.GetOpenIddictServerRequest() ?? throw new InvalidOperationException("The OpenID Connect request cannot be retrieved.");

        // Not logged in at the bank yet? Send them to the login page, and come back here afterwards.
        var login = await c.AuthenticateAsync(IdentityConstants.ApplicationScheme);
        if (!login.Succeeded)
        {
            var back = c.Request.PathBase + c.Request.Path + QueryString.Create(c.Request.HasFormContentType ? c.Request.Form.ToList() : c.Request.Query.ToList());
            return Results.Challenge(new AuthenticationProperties { RedirectUri = back }, [IdentityConstants.ApplicationScheme]);
        }

        var user = await users.GetUserAsync(login.Principal!) ?? throw new InvalidOperationException("The signed-in user no longer exists.");

        return await SignInResult(user, request.GetScopes(), scopes);
    }

    /// <summary>Build the identity the tokens will carry. Only what the platform needs goes in the ACCESS token.</summary>
    private static async Task<IResult> SignInResult(IdentityUser user, IEnumerable<string> requested, IOpenIddictScopeManager scopes)
    {
        var identity = new ClaimsIdentity(TokenValidationParameters.DefaultAuthenticationType, Claims.Name, Claims.Role);
        identity.SetClaim(Claims.Subject, user.Id)
                .SetClaim(Claims.Email, user.Email)
                .SetClaim(Claims.Name, user.UserName);
        identity.SetScopes(requested);
        identity.SetResources(await scopes.ListResourcesAsync(identity.GetScopes()).ToListAsync());   // -> "aud": travel-api
        identity.SetDestinations(Destinations);

        return Results.SignIn(new ClaimsPrincipal(identity), authenticationScheme: OpenIddictServerAspNetCoreDefaults.AuthenticationScheme);
    }

    /// <summary>
    /// Test environment only (see Startup/TestMembers.cs). OpenIddict has already checked the client's secret and that this client
    /// may use this grant. The result is an ordinary short-lived access token: no refresh token, no browser session.
    /// </summary>
    private static async Task<IResult> TestMember(OpenIddictRequest request, UserManager<IdentityUser> users, IOpenIddictScopeManager scopes)
    {
        var id = TestMembers.UserId((string?)request.GetParameter("member"));
        var user = id is null ? null : await users.FindByIdAsync(id);
        if (user is null)
            return Results.Forbid(new AuthenticationProperties(new Dictionary<string, string?>
            {
                [OpenIddictServerAspNetCoreConstants.Properties.Error] = Errors.InvalidGrant,
                [OpenIddictServerAspNetCoreConstants.Properties.ErrorDescription] = "Not a test member.",
            }), [OpenIddictServerAspNetCoreDefaults.AuthenticationScheme]);
        return await SignInResult(user, [TokenServer.ApiAudienceScope], scopes);   // only this scope, whatever was asked
    }

    // ---- Token: the client's direct, server-to-server call ----
    private static async Task<IResult> Exchange(HttpContext c, UserManager<IdentityUser> users, IOpenIddictScopeManager scopes, IConfiguration config)
    {
        var request = c.GetOpenIddictServerRequest() ?? throw new InvalidOperationException("The OpenID Connect request cannot be retrieved.");
        if (request.GrantType == TestMembers.GrantType && TestMembers.Enabled(config)) return await TestMember(request, users, scopes);
        if (!request.IsAuthorizationCodeGrantType() && !request.IsRefreshTokenGrantType())
            throw new InvalidOperationException("The specified grant type is not supported.");

        // OpenIddict has already validated the code (or refresh token), the PKCE verifier, redirect_uri and client.
        var result = await c.AuthenticateAsync(OpenIddictServerAspNetCoreDefaults.AuthenticationScheme);
        var principal = result.Principal!;

        // The user could have been deleted since the code/refresh token was issued.
        var user = await users.FindByIdAsync(principal.GetClaim(Claims.Subject) ?? "");
        if (user is null)
            return Results.Forbid(new AuthenticationProperties(new Dictionary<string, string?>
            {
                [OpenIddictServerAspNetCoreConstants.Properties.Error] = Errors.InvalidGrant,
                [OpenIddictServerAspNetCoreConstants.Properties.ErrorDescription] = "The user no longer exists.",
            }), [OpenIddictServerAspNetCoreDefaults.AuthenticationScheme]);

        return Results.SignIn(principal, authenticationScheme: OpenIddictServerAspNetCoreDefaults.AuthenticationScheme);
    }

    // ---- Logout: end the bank session, then let OpenIddict redirect back to the client ----
    private static async Task<IResult> Logout(SignInManager<IdentityUser> signIn)
    {
        await signIn.SignOutAsync();
        return Results.SignOut(new AuthenticationProperties { RedirectUri = "/" }, [OpenIddictServerAspNetCoreDefaults.AuthenticationScheme]);
    }

    /// <summary>Which token each claim may appear in. The access token gets only the subject; email/name go to the ID token only.</summary>
    private static IEnumerable<string> Destinations(Claim claim) => claim.Type switch
    {
        Claims.Subject => [Destinations_AccessToken, Destinations_IdentityToken],
        Claims.Name or Claims.Email => [Destinations_IdentityToken],
        _ => [Destinations_AccessToken],
    };
    private const string Destinations_AccessToken = OpenIddictConstants.Destinations.AccessToken;
    private const string Destinations_IdentityToken = OpenIddictConstants.Destinations.IdentityToken;
}
