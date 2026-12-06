namespace Platform.Intake.Partner;

/// <summary>One word of OUR vocabulary and what kind of thing it is (a component or a tag, see TermKinds).</summary>
public record CanonicalTerm(string Term, string Kind);

/// <summary>A partner's rules after intake: our words only, already validated. Nothing downstream ever sees the partner's own words.</summary>
public record PartnerRules(string PartnerId, int? MaxRecommendations, IReadOnlySet<CanonicalTerm> BannedTerms, int Version);

/// <summary>Stable error codes the concierge can rely on. Never reworded.</summary>
public static class PartnerRulesErrors
{
    public const string Unavailable = "PARTNER_RULES_UNAVAILABLE";   // we could not get the rules (down, slow, unknown partner)
    public const string Invalid = "PARTNER_RULES_INVALID";           // we got them but cannot trust them (malformed, wrong partner)
    public const string Unmapped = "PARTNER_TERM_UNMAPPED";          // a banned word has no translation, so we cannot honor it
    public const string MemberPartnerMismatch = "MEMBER_PARTNER_MISMATCH";           // the member's own record belongs to a different partner than the token implies
    public const string SafetyCheckFailed = "RECOMMENDATION_SAFETY_CHECK_FAILED";   // our own final check found the result breaking a rule: a bug, so nothing is shown
}

/// <summary>
/// Intake failed, so the member gets NO recommendations. Message is safe to show to a member or a model;
/// Detail has the internals (for the on-call engineer's logs only).
/// </summary>
public class PartnerRulesException(string code, string message, string? detail = null) : Exception(message)
{
    public string Code { get; } = code;
    public string? Detail { get; } = detail;
}
