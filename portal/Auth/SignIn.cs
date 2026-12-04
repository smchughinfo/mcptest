using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;

namespace Portal.Auth;

/// <summary>"Sign in with your bank": OpenID Connect authorization code flow with PKCE. ASP.NET's handler does the protocol.</summary>
public static class SignIn
{
    public const string SessionClaim = "portal_session";

    public static void AddBankSignIn(this IServiceCollection services, PortalOptions portal)
    {
        services.AddAuthentication(o =>
            {
                o.DefaultScheme = CookieAuthenticationDefaults.AuthenticationScheme;
                o.DefaultChallengeScheme = OpenIdConnectDefaults.AuthenticationScheme;
            })
            .AddCookie(o =>
            {
                o.Cookie.Name = "portal";
                o.Cookie.SameSite = SameSiteMode.Lax;
                o.ExpireTimeSpan = TimeSpan.FromHours(2);
            })
            .AddOpenIdConnect(o =>
            {
                o.Authority = portal.BankIssuer;
                o.RequireHttpsMetadata = portal.BankIssuer.StartsWith("https://");
                o.ClientId = "travel-portal";
                o.ClientSecret = portal.ClientSecret;
                o.ResponseType = "code";
                o.UsePkce = true;
                o.MapInboundClaims = false;
                o.Scope.Clear();
                foreach (var scope in new[] { "openid", "email", "offline_access", "recommendations:read" }) o.Scope.Add(scope);
                o.TokenValidationParameters.NameClaimType = "email";

                // Keep the tokens on the server; the cookie carries only a random id.
                o.Events.OnTokenValidated = context =>
                {
                    var reply = context.TokenEndpointResponse!;
                    var store = context.HttpContext.RequestServices.GetRequiredService<TokenStore>();
                    var id = store.Add(new MemberSession
                    {
                        AccessToken = reply.AccessToken, RefreshToken = reply.RefreshToken, IdToken = reply.IdToken,
                        ExpiresAt = DateTimeOffset.UtcNow.AddSeconds(int.Parse(reply.ExpiresIn)),
                    });
                    ((ClaimsIdentity)context.Principal!.Identity!).AddClaim(new Claim(SessionClaim, id));
                    return Task.CompletedTask;
                };
                o.Events.OnRedirectToIdentityProviderForSignOut = context =>
                {
                    context.ProtocolMessage.IdTokenHint = context.Properties.Items.TryGetValue("id_token", out var t) ? t : null;
                    return Task.CompletedTask;
                };
            });
        services.AddAuthorization();
    }
}
