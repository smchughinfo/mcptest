using System.Net;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

// Pretend bank: ASP.NET Core Identity + SQLite. Step 1 only: sign-up, login, account page.
// Token issuing (OpenIddict) comes later, when we connect this to the platform API.

var builder = WebApplication.CreateBuilder(args);
var dbPath = builder.Configuration["Bank:DbPath"] ?? "bank.db";

builder.Services.AddDbContext<BankDb>(o => o.UseSqlite($"Data Source={dbPath}"));
builder.Services.AddIdentity<IdentityUser, IdentityRole>(o =>
{
    o.Password.RequiredLength = 8;
    o.Password.RequireNonAlphanumeric = false;
    o.Password.RequireUppercase = false;
    o.User.RequireUniqueEmail = true;
})
.AddEntityFrameworkStores<BankDb>();
builder.Services.ConfigureApplicationCookie(o =>
{
    o.LoginPath = "/login";
    o.Cookie.HttpOnly = true;
    o.Cookie.SameSite = SameSiteMode.Lax;
});
builder.Services.AddAuthorization();
builder.Services.AddAntiforgery();
builder.Logging.AddFilter("Microsoft.EntityFrameworkCore", LogLevel.Warning);

var app = builder.Build();

// Demo shortcut: create the schema directly instead of using migrations.
using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<BankDb>();
    db.Database.EnsureCreated();
    var users = scope.ServiceProvider.GetRequiredService<UserManager<IdentityUser>>();
    // Alice has a fixed id so the platform's demo data can match it later.
    const string aliceId = "11111111-1111-1111-1111-111111111111";
    if (await users.FindByIdAsync(aliceId) is null)
    {
        var alice = new IdentityUser { Id = aliceId, UserName = "alice@bank.test", Email = "alice@bank.test" };
        var pw = builder.Configuration["Bank:AlicePassword"] ?? "alice-demo-pass1";
        var r = await users.CreateAsync(alice, pw);
        if (!r.Succeeded) throw new Exception("Seeding Alice failed: " + string.Join("; ", r.Errors.Select(e => e.Code)));
    }
}

app.UseAuthentication();
app.UseAuthorization();
app.UseAntiforgery();

static string H(string? s) => WebUtility.HtmlEncode(s ?? "");

static IResult Page(string title, string body) => Results.Content($$"""
<!doctype html><html lang="en"><head><meta charset="utf-8">
<meta name="viewport" content="width=device-width,initial-scale=1">
<title>{{title}} · Pretend Bank</title>
<style>
body{font:16px/1.5 system-ui,sans-serif;max-width:420px;margin:0 auto;padding:16px;background:#f4f6f8;color:#1a2330}
h1{font-size:1.3rem}.card{background:#fff;border:1px solid #d9dee5;border-radius:8px;padding:14px;margin:12px 0}
input{display:block;width:100%;padding:8px;margin:6px 0 12px;box-sizing:border-box;font-size:1rem}
button{padding:8px 14px;font-size:1rem}.err{color:#b00020}.dim{color:#5b6674;font-size:.85rem}
code{background:#eef1f4;padding:1px 4px;border-radius:4px;font-size:.8rem;word-break:break-all}
</style></head><body><h1>Pretend Bank</h1>{{body}}</body></html>
""", "text/html");

static string Token(HttpContext c, IAntiforgery af)
{
    var t = af.GetAndStoreTokens(c);
    return $"<input type=\"hidden\" name=\"{H(t.FormFieldName)}\" value=\"{H(t.RequestToken)}\">";
}

app.MapGet("/health", () => Results.Ok(new { status = "ok" }));

app.MapGet("/", (HttpContext c) => c.User.Identity?.IsAuthenticated == true
    ? Results.Redirect("/account")
    : Page("Welcome", """<div class="card">Welcome. <a href="/login">Log in</a> or <a href="/register">open an account</a>.</div>"""));

app.MapGet("/register", (HttpContext c, IAntiforgery af, string? error) => Page("Open an account", $"""
<div class="card"><form method="post" action="/register">{Token(c, af)}
<label>Email<input name="email" type="email" required autocomplete="email"></label>
<label>Password (8+ chars)<input name="password" type="password" required autocomplete="new-password"></label>
<button>Open account</button>{(error is null ? "" : $"<p class=\"err\">{H(error)}</p>")}
</form></div><p class="dim"><a href="/login">Already have an account?</a></p>
"""));

app.MapPost("/register", async (HttpContext c, [Microsoft.AspNetCore.Mvc.FromForm] string email, [Microsoft.AspNetCore.Mvc.FromForm] string password,
    UserManager<IdentityUser> users, SignInManager<IdentityUser> signIn) =>
{
    var user = new IdentityUser { UserName = email, Email = email };
    var r = await users.CreateAsync(user, password);
    if (!r.Succeeded) return Results.Redirect("/register?error=" + Uri.EscapeDataString(string.Join(" ", r.Errors.Select(e => e.Description))));
    await signIn.SignInAsync(user, isPersistent: false);
    return Results.Redirect("/account");
});

app.MapGet("/login", (HttpContext c, IAntiforgery af, string? error) => Page("Log in", $"""
<div class="card"><form method="post" action="/login">{Token(c, af)}
<label>Email<input name="email" type="email" required autocomplete="email"></label>
<label>Password<input name="password" type="password" required autocomplete="current-password"></label>
<button>Log in</button>{(error is null ? "" : $"<p class=\"err\">{H(error)}</p>")}
</form></div><p class="dim"><a href="/register">Open an account</a></p>
"""));

app.MapPost("/login", async ([Microsoft.AspNetCore.Mvc.FromForm] string email, [Microsoft.AspNetCore.Mvc.FromForm] string password,
    SignInManager<IdentityUser> signIn) =>
{
    var r = await signIn.PasswordSignInAsync(email, password, isPersistent: false, lockoutOnFailure: false);
    return r.Succeeded ? Results.Redirect("/account") : Results.Redirect("/login?error=" + Uri.EscapeDataString("Wrong email or password."));
});

app.MapGet("/account", async (HttpContext c, IAntiforgery af, UserManager<IdentityUser> users) =>
{
    var user = await users.GetUserAsync(c.User);
    if (user is null) return Results.Redirect("/login");
    return Page("Account", $"""
<div class="card"><b>{H(user.Email)}</b><br>Checking balance: <b>$1,234.56</b> <span class="dim">(pretend)</span>
<p class="dim">Your member id (becomes <code>sub</code> in tokens later):<br><code>{H(user.Id)}</code></p></div>
<form method="post" action="/logout">{Token(c, af)}<button>Log out</button></form>
""");
});

app.MapPost("/logout", async (SignInManager<IdentityUser> signIn) =>
{
    await signIn.SignOutAsync();
    return Results.Redirect("/");
});

app.Run();

public class BankDb(DbContextOptions<BankDb> options) : IdentityDbContext<IdentityUser>(options);
