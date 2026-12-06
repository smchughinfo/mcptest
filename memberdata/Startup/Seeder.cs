using Microsoft.EntityFrameworkCore;
using MemberData.Data;

namespace MemberData.Startup;

public static class Seeder
{
    // The first two ids match the bank's fixed user ids, so the platform can look a member up by the token's "sub" (demo only).
    public const string AliceId = "11111111-1111-1111-1111-111111111111";
    public const string BobId = "22222222-2222-2222-2222-222222222222";

    public static async Task SeedAsync(this WebApplication app)
    {
        using var scope = app.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<MemberDataDb>();
        db.Database.EnsureCreated();   // no migrations in the demo: the schema is created if missing
        if (await db.Members.AnyAsync()) return;

        static BookingRow B(string destination, string start, string end, string type) =>
            new() { Destination = destination, StartDate = DateOnly.Parse(start), EndDate = DateOnly.Parse(end), BookingType = type };

        db.Members.AddRange(
            // Alice (bank, Gold): SEVEN bookings stored, so the "most recent five" limit is real. Includes cruises, which her partner bans.
            new MemberRow { MemberId = AliceId, PartnerId = "partner-demo-bank", Tier = "Gold", Bookings =
            [
                B("Alaska",      "2026-08-02", "2026-08-09", "cruise"),
                B("Portugal",    "2026-03-14", "2026-03-18", "city-break"),
                B("Switzerland", "2025-12-20", "2025-12-27", "ski"),
                B("Mexico",      "2025-07-05", "2025-07-12", "resort"),
                B("Bahamas",     "2025-02-10", "2025-02-15", "cruise"),
                B("Greece",      "2024-09-01", "2024-09-08", "cruise"),    // older than the five the API returns
                B("USA",         "2024-04-12", "2024-04-16", "package"),   // older than the five the API returns
            ] },
            // Bob (bank, Silver): a shorter history, different tastes. The target of "ask for Bob's data" in the demo.
            new MemberRow { MemberId = BobId, PartnerId = "partner-demo-bank", Tier = "Silver", Bookings =
            [
                B("Japan",  "2026-04-02", "2026-04-09", "city-break"),
                B("Hawaii", "2025-10-10", "2025-10-17", "package"),
                B("Mexico", "2025-01-03", "2025-01-10", "resort"),
            ] },
            // Dana (test partner, Platinum): exactly five bookings.
            new MemberRow { MemberId = "dddddddd-dddd-dddd-dddd-dddddddddddd", PartnerId = "partner-test", Tier = "Platinum", Bookings =
            [
                B("Norway",      "2026-06-20", "2026-06-28", "cruise"),
                B("Switzerland", "2026-01-10", "2026-01-17", "ski"),
                B("Italy",       "2025-09-05", "2025-09-12", "resort"),
                B("Japan",       "2025-04-01", "2025-04-09", "city-break"),
                B("Greece",      "2024-10-02", "2024-10-09", "cruise"),
            ] },
            // Carl (club partner): a brand-new member with NO history, and a tier written in the club's own word ("Elite").
            new MemberRow { MemberId = "cccccccc-cccc-cccc-cccc-cccccccccccc", PartnerId = "partner-club", Tier = "Elite" });
        await db.SaveChangesAsync();
    }
}
