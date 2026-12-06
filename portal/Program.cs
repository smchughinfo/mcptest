using Portal;
using Portal.Auth;
using Portal.Cases;
using Portal.Chat;
using Portal.Dev;
using Portal.Endpoints;

// The bank's member travel portal (demo stand-in): sign in with the bank, then chat with a concierge.

var builder = WebApplication.CreateBuilder(args);
var portal = builder.Configuration.GetSection("Portal").Get<PortalOptions>() ?? new PortalOptions();
builder.Services.Configure<PortalOptions>(builder.Configuration.GetSection("Portal"));
builder.Services.AddBankSignIn(portal);                              // Auth/SignIn.cs
builder.Services.AddHttpClient();
builder.Services.AddSingleton(sp => new TokenStore(sp.GetRequiredService<IHttpClientFactory>().CreateClient(), sp.GetRequiredService<Microsoft.Extensions.Options.IOptions<PortalOptions>>()));
builder.Services.AddHttpClient<Concierge>(c => c.Timeout = TimeSpan.FromSeconds(90));   // Chat/Concierge.cs
builder.Services.AddSingleton<Limits>();
builder.Services.AddSingleton<DevConversations>();                   // Dev/: the developer view (X-ray)
builder.Services.AddSingleton<TestMemberTokens>();
builder.Services.AddSingleton<PlatformClient>();
builder.Services.AddSingleton<ICaseFiles>(_ => portal.CasesContainerUrl.Length > 0      // Cases/: saved test cases
    ? new BlobCaseFiles(new Uri(portal.CasesContainerUrl)) : new FolderCaseFiles(portal.CasesFolder));
builder.Services.AddSingleton<CaseStore>();
builder.Services.AddSingleton<Readiness>();                          // Readiness.cs

var app = builder.Build();
app.UseAuthentication();
app.UseAuthorization();
app.UseDefaultFiles();
// "no-cache" = ask every time, and a 304 if nothing changed. Without it browsers guess, and an old script ran against new HTML.
app.UseStaticFiles(new StaticFileOptions { OnPrepareResponse = c => c.Context.Response.Headers.CacheControl = "no-cache" });
app.MapGet("/ready", (HttpContext c, Readiness r, CancellationToken ct) => r.CheckAsync(c, ct));
app.MapPortalEndpoints();                                            // Endpoints/PortalEndpoints.cs
app.MapDeveloperEndpoints();                                         // Dev/DevEndpoints.cs
app.Run();
