using Platform.Domain;
using Platform.Intake.Partner;

namespace Platform.Decisions;

/// <summary>What an offer is really made of, in our vocabulary. The catalog LABEL is deliberately not here: it is never consulted.</summary>
public record OfferTerms(IReadOnlySet<string> Components, IReadOnlySet<string> Tags);

public static class OfferExclusions
{
    /// <summary>
    /// An offer is banned if ANY banned term is among its components or its tags. A banned term only looks where its kind says
    /// (component terms against components, tag terms against tags), so a tag can never be mistaken for a component.
    /// Exact, deterministic, no guessing: this is a set intersection.
    /// </summary>
    public static bool IsBanned(OfferTerms offer, IReadOnlySet<CanonicalTerm> banned) =>
        banned.Any(t => t.Kind switch
        {
            TermKinds.Component => offer.Components.Contains(t.Term),
            TermKinds.Tag => offer.Tags.Contains(t.Term),
            _ => throw new InvalidOperationException($"banned term '{t.Term}' has unknown kind '{t.Kind}'; intake should have refused it"),
        });
}
