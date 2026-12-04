using static Bank.Web.Html;

namespace Bank.Endpoints;

/// <summary>Pages anyone can see: health check and the landing page.</summary>
public static class PublicEndpoints
{
    public static void MapPublicEndpoints(this WebApplication app)
    {
        // Open to any origin so the landing page can tell when the app has woken up.
        app.MapGet("/health", (HttpContext c) => { c.Response.Headers.AccessControlAllowOrigin = "*"; return Results.Ok(new { status = "ok" }); });
        app.MapGet("/", Home);
    }

    private static IResult Home(HttpContext c) =>
        c.User.Identity?.IsAuthenticated == true
            ? Results.Redirect("/account")
            : Page("Welcome", """<div class="card">Welcome. <a href="/login">Log in</a> or <a href="/register">open an account</a>.</div>""");
}
