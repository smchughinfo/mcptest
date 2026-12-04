using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using MemberData.Data;

namespace MemberData.Endpoints;

public record BookingRecord(string Destination, DateOnly StartDate, DateOnly EndDate, string BookingType);
/// <summary>What a consumer sees. The partner id is IN the answer, so a caller can check the member belongs to who it thinks.</summary>
public record MemberRecord(string MemberId, string PartnerId, string Tier, IReadOnlyList<BookingRecord> Bookings);

public static partial class MemberEndpoints
{
    public const int MaxBookings = 5;   // "last 5 bookings": the contract with consumers

    public static void MapMemberEndpoints(this WebApplication app)
    {
        app.MapGet("/health", () => Results.Ok(new { status = "ok" }));
        app.MapGet("/members/{memberId}", GetMember);
    }

    private static async Task<IResult> GetMember(string memberId, MemberDataDb db, CancellationToken ct)
    {
        if (!IdPattern().IsMatch(memberId)) return Results.BadRequest(new { error = "memberId must be 1-64 letters, digits or '-'." });
        var m = await db.Members.AsNoTracking().FirstOrDefaultAsync(x => x.MemberId == memberId, ct);
        if (m is null) return Results.NotFound(new { error = "unknown member" });

        var recent = await db.Bookings.AsNoTracking().Where(b => b.MemberId == memberId)
            .OrderByDescending(b => b.StartDate).ThenByDescending(b => b.Id).Take(MaxBookings)
            .Select(b => new BookingRecord(b.Destination, b.StartDate, b.EndDate, b.BookingType)).ToListAsync(ct);
        return Results.Ok(new MemberRecord(m.MemberId, m.PartnerId, m.Tier, recent));
    }

    [GeneratedRegex("^[A-Za-z0-9-]{1,64}$")]
    private static partial Regex IdPattern();
}
