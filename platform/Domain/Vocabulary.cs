namespace Platform.Domain;

/// <summary>The sorts of word in the vocabulary. Offers are described with components and tags only; a tier is how a member is ranked; an event kind is a sort of local event.</summary>
public static class TermKinds
{
    public const string Component = "component", Tag = "tag", Tier = "tier", Event = "event";

    /// <summary>The words partner bans and the model's include/avoid arguments may use.</summary>
    public static bool IsOfferWord(string kind) => kind is Component or Tag;
}

/// <summary>The kinds of local event. One list: it seeds the Terms table AND is the enum the weekly search job hands to its model, so the two cannot drift.</summary>
public static class EventKinds
{
    public static readonly (string Term, string Description)[] All =
    [
        ("concert", "Live music and concerts"), ("convention", "Trade shows, expos, congresses and conferences"),
        ("festival", "Festivals, parades and public celebrations"), ("market", "Markets, fairs and food events"),
        ("sports", "Sports matches, races and competitions"), ("performing-arts", "Theatre, opera, ballet, dance and comedy"),
        ("exhibition", "Museum and gallery shows, exhibitions"), ("attraction", "Sights, tours and experiences open to visitors"),
        ("seasonal", "Seasonal happenings such as lights, snow events or whale watching"), ("nightlife", "Clubs, bars and late-night events"),
        ("other", "Anything that fits none of the other kinds"),
    ];
}

/// <summary>
/// One word of OUR canonical vocabulary, agreed in the catalog contract. Offers are described only with these words
/// (enforced by foreign keys), and partner rules are translated into them. Kind says what sort of word it is (see <see cref="TermKinds"/>).
/// </summary>
public class VocabularyTerm
{
    public string Term { get; set; } = "";
    public string Kind { get; set; } = "";
    public string Description { get; set; } = "";
}

/// <summary>
/// Part of a partner's contract: what one of THEIR words means in OUR vocabulary. One row per word, per partner.
/// Onboarding a partner is writing the contract plus these rows: data, not a deploy. Whether the word is a component or a
/// tag comes from the canonical term's Kind, so it is stored once.
/// </summary>
public class PartnerTermMap
{
    public int Id { get; set; }
    public string PartnerId { get; set; } = "";
    public string PartnerTerm { get; set; } = "";
    public string CanonicalTerm { get; set; } = "";
}
