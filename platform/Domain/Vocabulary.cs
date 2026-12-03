namespace Platform.Domain;

/// <summary>
/// One word of OUR canonical vocabulary, agreed in the catalog contract. Offers are described only with these words
/// (enforced by foreign keys), and partner rules are translated into them. Kind is "component" or "tag".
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
