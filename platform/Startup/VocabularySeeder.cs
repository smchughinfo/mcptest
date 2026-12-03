using Microsoft.EntityFrameworkCore;
using Platform.Data;
using Platform.Domain;

namespace Platform.Startup;

public static class VocabularySeeder
{
    /// <summary>Seeds the canonical vocabulary and each partner's translation into it. Must run before the catalog (offers reference these words).</summary>
    public static async Task SeedVocabularyAsync(this PlatformDb db)
    {
        if (await db.Terms.AnyAsync()) return;

        db.Terms.AddRange(
            new VocabularyTerm { Term = "flight",        Kind = "component", Description = "Air travel" },
            new VocabularyTerm { Term = "hotel",         Kind = "component", Description = "Accommodation" },
            new VocabularyTerm { Term = "cruise",        Kind = "component", Description = "A sea or river voyage" },
            new VocabularyTerm { Term = "car",           Kind = "component", Description = "Rental car" },
            new VocabularyTerm { Term = "activity",      Kind = "component", Description = "Tours, lift passes and similar" },
            new VocabularyTerm { Term = "all-inclusive", Kind = "tag",       Description = "Meals and drinks included" });

        // Each partner's contract: what their words mean in ours. partner-dev bans nothing, so it has no rows.
        db.PartnerTermMaps.AddRange(
            new PartnerTermMap { PartnerId = "partner-demo-bank", PartnerTerm = "cruise",        CanonicalTerm = "cruise" },
            new PartnerTermMap { PartnerId = "partner-club",      PartnerTerm = "cruises",       CanonicalTerm = "cruise" },
            new PartnerTermMap { PartnerId = "partner-club",      PartnerTerm = "all inclusive", CanonicalTerm = "all-inclusive" });
        await db.SaveChangesAsync();
    }
}
