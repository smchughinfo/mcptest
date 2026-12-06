using Microsoft.EntityFrameworkCore;
using Platform.Data;
using Platform.Domain;

namespace Platform.Startup;

public static class VocabularySeeder
{
    /// <summary>The kinds of local event. One list: it seeds the Terms table AND is the enum the weekly search job hands to its model, so the two cannot drift.</summary>
    public static readonly (string Term, string Description)[] EventKinds =
    [
        ("concert", "Live music and concerts"), ("convention", "Trade shows, expos, congresses and conferences"),
        ("festival", "Festivals, parades and public celebrations"), ("market", "Markets, fairs and food events"),
        ("sports", "Sports matches, races and competitions"), ("performing-arts", "Theatre, opera, ballet, dance and comedy"),
        ("exhibition", "Museum and gallery shows, exhibitions"), ("attraction", "Sights, tours and experiences open to visitors"),
        ("seasonal", "Seasonal happenings such as lights, snow events or whale watching"), ("nightlife", "Clubs, bars and late-night events"),
        ("other", "Anything that fits none of the other kinds"),
    ];

    /// <summary>Seeds the canonical vocabulary and each partner's translation into it. Must run before the catalog (offers reference these words).</summary>
    public static async Task SeedVocabularyAsync(this PlatformDb db)
    {
        // Idempotent: adds whatever is missing, so new words reach an existing database without a reset.
        VocabularyTerm T(string term, string kind, string description) => new() { Term = term, Kind = kind, Description = description };
        VocabularyTerm[] wanted =
        [
            T("flight", "component", "Air travel"), T("hotel", "component", "Accommodation"), T("cruise", "component", "A sea or river voyage"),
            T("car", "component", "Rental car"), T("activity", "component", "Tours, lift passes and similar"), T("all-inclusive", "tag", "Meals and drinks included"),
            // Stable, partner-style attributes only. Never weather or season words ("cold", "summer"): those change, so the model gets numbers instead (get_climate).
            T("free-cancellation", "tag", "Can be cancelled without a fee"), T("adults-only", "tag", "Guests must be adults"), T("kids-club", "tag", "Supervised children's activities on site"),
            // The kinds of local event (EventKinds above). Kind "event" keeps them out of the offer words: the offer filters only read component/tag.
            ..EventKinds.Select(k => T(k.Term, "event", k.Description)),
            T("silver", "tier", "Entry loyalty tier"), T("gold", "tier", "Middle loyalty tier"), T("platinum", "tier", "Top loyalty tier"),
        ];
        var have = (await db.Terms.Select(t => t.Term).ToListAsync()).ToHashSet();
        db.Terms.AddRange(wanted.Where(t => !have.Contains(t.Term)));
        await db.SaveChangesAsync();

        // Each partner's contract: what their words mean in ours. partner-dev bans nothing, so it has no ban words.
        PartnerTermMap M(string partner, string theirs, string ours) => new() { PartnerId = partner, PartnerTerm = theirs, CanonicalTerm = ours };
        var maps = new[]
        {
            M("partner-demo-bank", "cruise", "cruise"),
            M("partner-club", "cruises", "cruise"), M("partner-club", "all inclusive", "all-inclusive"),
            // loyalty tiers, in each partner's own words (the club calls them Member / Elite / Premier)
            M("partner-demo-bank", "Silver", "silver"), M("partner-demo-bank", "Gold", "gold"), M("partner-demo-bank", "Platinum", "platinum"),
            M("partner-dev", "Silver", "silver"), M("partner-dev", "Gold", "gold"), M("partner-dev", "Platinum", "platinum"),
            M("partner-club", "Member", "silver"), M("partner-club", "Elite", "gold"), M("partner-club", "Premier", "platinum"),
        };
        var haveMaps = (await db.PartnerTermMaps.Select(m => new { m.PartnerId, m.PartnerTerm }).ToListAsync()).Select(m => (m.PartnerId, m.PartnerTerm)).ToHashSet();
        db.PartnerTermMaps.AddRange(maps.Where(m => !haveMaps.Contains((m.PartnerId, m.PartnerTerm))));
        await db.SaveChangesAsync();
    }
}
