using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Identity;
using static Bank.Web.Html;

namespace Bank.Endpoints;

/// <summary>The logged-in customer's account page.</summary>
public static class AccountEndpoints
{
    public static void MapAccountEndpoints(this WebApplication app) => app.MapGet("/account", Account);

    private static async Task<IResult> Account(HttpContext c, IAntiforgery af, UserManager<IdentityUser> users)
    {
        var user = await users.GetUserAsync(c.User);
        if (user is null) return Results.Redirect("/login");
        var portal = c.RequestServices.GetRequiredService<IConfiguration>()["Bank:PortalUrl"];   // none: the travel link is not shown

        return Page("Account", "account", [.. Antiforgery(c, af), ("email", user.Email), ("memberId", user.Id), ("portal", portal)]);
    }
}
