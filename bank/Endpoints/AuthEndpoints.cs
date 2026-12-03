using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using static Bank.Web.Html;

namespace Bank.Endpoints;

/// <summary>Sign-up, login and logout.</summary>
public static class AuthEndpoints
{
    public static void MapAuthEndpoints(this WebApplication app)
    {
        app.MapGet("/register", RegisterForm);
        app.MapPost("/register", Register);
        app.MapGet("/login", LoginForm);
        app.MapPost("/login", Login);
        app.MapPost("/logout", Logout);
    }

    // ---- Register ----
    private static IResult RegisterForm(HttpContext c, IAntiforgery af, string? error) => Page("Open an account", $"""
<div class="card"><form method="post" action="/register">{AntiforgeryField(c, af)}
<label>Email<input name="email" type="email" required autocomplete="email"></label>
<label>Password (8+ chars)<input name="password" type="password" required autocomplete="new-password"></label>
<button>Open account</button>{ErrorLine(error)}
</form></div><p class="dim"><a href="/login">Already have an account?</a></p>
""");

    private static async Task<IResult> Register([FromForm] string email, [FromForm] string password,
        UserManager<IdentityUser> users, SignInManager<IdentityUser> signIn)
    {
        var user = new IdentityUser { UserName = email, Email = email };
        var result = await users.CreateAsync(user, password);
        if (!result.Succeeded)
            return Results.Redirect("/register?error=" + Uri.EscapeDataString(string.Join(" ", result.Errors.Select(e => e.Description))));

        await signIn.SignInAsync(user, isPersistent: false);
        return Results.Redirect("/account");
    }

    // ---- Login ----
    private static IResult LoginForm(HttpContext c, IAntiforgery af, string? error, string? returnUrl) => Page("Log in", $"""
<div class="card"><form method="post" action="/login">{AntiforgeryField(c, af)}<input type="hidden" name="returnUrl" value="{Encode(returnUrl)}">
<label>Email<input name="email" type="email" required autocomplete="email"></label>
<label>Password<input name="password" type="password" required autocomplete="current-password"></label>
<button>Log in</button>{ErrorLine(error)}
</form></div><p class="dim"><a href="/register">Open an account</a></p>
""");

    private static async Task<IResult> Login([FromForm] string email, [FromForm] string password, [FromForm] string? returnUrl, SignInManager<IdentityUser> signIn)
    {
        var result = await signIn.PasswordSignInAsync(email, password, isPersistent: false, lockoutOnFailure: false);
        if (result.Succeeded) return Results.Redirect(IsLocal(returnUrl) ? returnUrl! : "/account");
        return Results.Redirect("/login?error=" + Uri.EscapeDataString("Wrong email or password.") + (IsLocal(returnUrl) ? "&returnUrl=" + Uri.EscapeDataString(returnUrl!) : ""));
    }

    /// <summary>Only follow return URLs that stay on this site (blocks open-redirect tricks like //evil.com or /\\evil.com).</summary>
    private static bool IsLocal(string? url) =>
        !string.IsNullOrEmpty(url) && url[0] == '/' && (url.Length == 1 || (url[1] != '/' && url[1] != '\\'));

    // ---- Logout ----
    private static async Task<IResult> Logout(SignInManager<IdentityUser> signIn)
    {
        await signIn.SignOutAsync();
        return Results.Redirect("/");
    }

    private static string ErrorLine(string? error) => error is null ? "" : $"<p class=\"err\">{Encode(error)}</p>";
}
