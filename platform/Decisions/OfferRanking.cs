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

        var points = Points(member, index);
        var ranked = offers.OrderByDescending(o => points(o).Total);
        return member.Tier == "platinum"
            ? ranked.ThenByDescending(o => o.PricePerPerson).ThenBy(o => o.Id)
            : ranked.ThenBy(o => o.PricePerPerson).ThenBy(o => o.Id);
    }

    /// <summary>One offer's points and what earned them. Same scoring function as the ordering, so the explanation cannot disagree with it.</summary>
    public static RankedOffer Explain(Offer offer, MemberContext? member, LocationIndex? index = null)
    {
        if (member is null) return new RankedOffer(offer.Id, 0, ["not personalized: cheapest first"]);
        var (total, liked, fresh) = Points(member, index)(offer);
        var reasons = new List<string>();
        if (liked) reasons.Add($"+2 member has booked {offer.Category.ToLowerInvariant()} recently");
        if (fresh) reasons.Add("+1 no stop in a recently booked place");
        reasons.Add(member.Tier == "platinum" ? "tie-break: Platinum, pricier first" : "tie-break: cheaper first");
        return new RankedOffer(offer.Id, total, reasons);
    }

    private static Func<Offer, (int Total, bool Liked, bool Fresh)> Points(MemberContext member, LocationIndex? index)
    {
        var likedTypes = member.Recent.Select(b => b.BookingType).ToHashSet();
        var places = index ?? LocationIndex.Empty;
        var visited = member.Recent.Select(b => b.Destination).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return o =>
        {
            var liked = likedTypes.Contains(o.Category.ToLowerInvariant());
            var fresh = !places.ExpandStops(o.Locations.Select(l => l.Location)).Any(visited.Contains);
            return ((liked ? 2 : 0) + (fresh ? 1 : 0), liked, fresh);
        };
    }
}
