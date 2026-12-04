using Platform.Domain;
using Platform.Intake.Member;

namespace Platform.Decisions;

/// <summary>
/// Orders offers for a member. Small on purpose, and explainable in one breath:
///   score = +2 if the offer's category is a kind of trip the member has booked recently, +1 if its destination is NOT one they recently visited.
/// Equal scores: Platinum members see the pricier offer first, everyone else the cheaper; then by id so the answer never wobbles.
/// It only ORDERS: it never adds an offer and never lets a banned one back in (bans ran before this).
/// With no member context (unknown member, service down) it is simply cheapest first.
/// </summary>
public static class OfferRanking
{
    public static IEnumerable<Offer> Order(IEnumerable<Offer> offers, MemberContext? member, LocationIndex? index = null)
    {
        if (member is null) return offers.OrderBy(o => o.PricePerPerson).ThenBy(o => o.Id);

        var likedTypes = member.Recent.Select(b => b.BookingType).ToHashSet();
        var places = index ?? LocationIndex.Empty;
        var visited = member.Recent.Select(b => b.Destination).ToHashSet(StringComparer.OrdinalIgnoreCase);
        bool Visited(Offer o) => places.ExpandStops(o.Locations.Select(l => l.Location)).Any(visited.Contains);
        int Score(Offer o) => (likedTypes.Contains(o.Category.ToLowerInvariant()) ? 2 : 0) + (Visited(o) ? 0 : 1);

        var ranked = offers.OrderByDescending(Score);
        return member.Tier == "platinum"
            ? ranked.ThenByDescending(o => o.PricePerPerson).ThenBy(o => o.Id)
            : ranked.ThenBy(o => o.PricePerPerson).ThenBy(o => o.Id);
    }
}
