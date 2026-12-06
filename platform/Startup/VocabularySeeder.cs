using Microsoft.EntityFrameworkCore;
using Platform.Data;
using Platform.Domain;

namespace Platform.Startup;

public static class VocabularySeeder
{
    /// <summary>Seeds the canonical vocabulary and each partner's translation into it. Must run before the catalog (offers reference these words).</summary>
    public static async Task SeedVocabularyAsync(this PlatformDb db)
    {
        // Idempotent: adds whatever is missing, so new words reach an existing database without a reset.
        VocabularyTerm T(string term, string kind, string description) => new() { Term = term, Kind = kind, Description = description };
        VocabularyTerm[] wanted =
        [
            T("flight", TermKinds.Component, "Air travel"), T("hotel", TermKinds.Component, "Accommodation"), T("cruise", TermKinds.Component, "A sea or river voyage"),
            T("car", TermKinds.Component, "Rental car"), T("activity", TermKinds.Component, "Tours, lift passes and similar"), T("all-inclusive", TermKinds.Tag, "Meals and drinks included"),
            // Stable, partner-style attributes only. Never weather or season words ("cold", "summer"): those change, so the model gets numbers instead (get_climate).
            T("free-cancellation", TermKinds.Tag, "Can be cancelled without a fee"), T("adults-only", TermKinds.Tag, "Guests must be adults"), T("kids-club", TermKinds.Tag, "Supervised children's activities on site"),
            // The kinds of local event (Domain/Vocabulary.cs). Their own term kind keeps them out of the offer words: the offer filters only read components and tags.
            ..EventKinds.All.Select(k => T(k.Term, TermKinds.Event, k.Description)),
            T("silver", TermKinds.Tier, "Entry loyalty tier"), T("gold", TermKinds.Tier, "Middle loyalty tier"), T("platinum", TermKinds.Tier, "Top loyalty tier"),
        ];
        var have = (await db.Terms.Select(t => t.Term).ToListAsync()).ToHashSet();
        db.Terms.AddRange(wanted.Where(t => !have.Contains(t.Term)));
        await db.SaveChangesAsync();

        // Each partner's contract: what their words mean in ours. partner-test (the test partner) bans nothing, so it has no ban words.
        PartnerTermMap M(string partner, string theirs, string ours) => new() { PartnerId = partner, PartnerTerm = theirs, CanonicalTerm = ours };
        var maps = new[]
        {
            M("partner-demo-bank", "cruise", "cruise"),
            M("partner-club", "cruises", "cruise"), M("partner-club", "all inclusive", "all-inclusive"),
            // loyalty tiers, in each partner's own words (the club calls them Member / Elite / Premier)
            M("partner-demo-bank", "Silver", "silver"), M("partner-demo-bank", "Gold", "gold"), M("partner-demo-bank", "Platinum", "platinum"),
            M("partner-test", "Silver", "silver"), M("partner-test", "Gold", "gold"), M("partner-test", "Platinum", "platinum"),
            M("partner-club", "Member", "silver"), M("partner-club", "Elite", "gold"), M("partner-club", "Premier", "platinum"),
        };
        var haveMaps = (await db.PartnerTermMaps.Select(m => new { m.PartnerId, m.PartnerTerm }).ToListAsync()).Select(m => (m.PartnerId, m.PartnerTerm)).ToHashSet();
        db.PartnerTermMaps.AddRange(maps.Where(m => !haveMaps.Contains((m.PartnerId, m.PartnerTerm))));
        await db.SaveChangesAsync();
    }
}
