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

        return Page("Account", $"""
<div class="card"><b>{Encode(user.Email)}</b><br>Checking balance: <b>$1,234.56</b> <span class="dim">(pretend)</span>
<p class="dim">Your member id (becomes <code>sub</code> in tokens later):<br><code>{Encode(user.Id)}</code></p></div>
<form method="post" action="/logout">{AntiforgeryField(c, af)}<button>Log out</button></form>
""");
    }
}
