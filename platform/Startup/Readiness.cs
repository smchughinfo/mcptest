using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Platform.Auth;
using Platform.Data;
using Platform.Intake.Member;
using Platform.Intake.Partner;

namespace Platform.Startup;

/// <summary>
/// "/health" says the process is up. "/ready" says a member's request would actually work: the catalog is loaded, both upstream
/// services answer, and the trusted issuers' signing keys can be fetched. Reports only which part is not ready, never why.
/// </summary>
public static class Readiness
{
    public static void MapReadiness(this WebApplication app) => app.MapGet("/ready", async (HttpContext c, PlatformDb db, IssuerKeys keys,
        IOptions<AuthOptions> auth, IOptions<PartnerConfigOptions> partner, IOptions<MemberDataOptions> member, CancellationToken ct) =>
    {
        c.Response.Headers.AccessControlAllowOrigin = "*";   // the landing page reads this from another site
        c.Response.Headers.CacheControl = "no-store";
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
        var trusted = auth.Value.Issuers.Where(i => i.JwksUrl is not null).ToList();
        // A real partner of a trusted issuer must be readable: that is the lookup a member's request cannot do without.
        var partnerUrl = new Uri(new Uri(partner.Value.BaseUrl), "partners/" + (trusted.FirstOrDefault() ?? auth.Value.Issuers.First()).PartnerId);

        var parts = new Dictionary<string, bool>
        {
            ["catalog"] = await Try(() => db.Offers.AnyAsync(ct)),
            ["partnerConfig"] = await Try(async () => (await http.GetAsync(partnerUrl, ct)).IsSuccessStatusCode),
            ["memberData"] = await Try(async () => (await http.GetAsync(new Uri(new Uri(member.Value.BaseUrl), "health"), ct)).IsSuccessStatusCode),
            ["signingKeys"] = await Try(() => Task.Run(() => trusted.All(i => keys.For(i.Issuer, null).Any()), ct)),
        };
        return Results.Json(new { ready = parts.Values.All(v => v), parts }, statusCode: parts.Values.All(v => v) ? 200 : 503);
    });

    private static async Task<bool> Try(Func<Task<bool>> check)
    {
        try { return await check(); }
        catch (Exception) { return false; }
    }
}
