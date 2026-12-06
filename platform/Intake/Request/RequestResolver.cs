using Microsoft.EntityFrameworkCore;
using Platform.Data;
using Platform.Decisions;
using Platform.Domain;
using Platform.Intake.Partner;

namespace Platform.Intake.Request;

/// <summary>The member's preferences after validation, in OUR vocabulary. Everything in it can only narrow results.</summary>
public record ResolvedRequest(IReadOnlyList<CanonicalTerm> Include, IReadOnlyList<CanonicalTerm> Avoid, IReadOnlySet<string>? Locations, int? MaxPricePerPerson, LocationIndex Index)
{
    /// <summary>The place names as asked (in our spelling), before each was widened to everything inside it. For the trace.</summary>
    public IReadOnlyList<string> AskedLocations { get; init; } = [];

    public static ResolvedRequest None(LocationIndex? index = null) => new([], [], null, null, index ?? LocationIndex.Empty);
}

public static class RequestErrors
{
    public const string UnknownValue = "UNKNOWN_FILTER_VALUE";
    public const string UnknownLocation = "UNKNOWN_LOCATION";
}

/// <summary>A preference the model sent that is not in our vocabulary. The message TEACHES: it lists what would have been valid, so the model can retry.</summary>
public class RequestValueException(string code, string message) : Exception(message)
{
    public string Code { get; } = code;
}

/// <summary>
/// Turns the model's free strings into our closed vocabulary, or says exactly what would have worked. It never guesses what was meant:
/// the model is good at choosing from a list, so we give it the list and let it choose again.
/// </summary>
public class RequestResolver(PlatformDb db)
{
    public async Task<ResolvedRequest> ResolveAsync(RecommendationRequest raw, CancellationToken ct)
    {
        var terms = await db.Terms.AsNoTracking().Where(t => t.Kind == TermKinds.Component || t.Kind == TermKinds.Tag).ToListAsync(ct);
        var rows = await db.Locations.AsNoTracking().ToListAsync(ct);
        var index = new LocationIndex(rows.Select(r => (r.Name, r.Parent)));

        var include = ResolveTerms(raw.Include, terms);
        var avoid = ResolveTerms(raw.Avoid, terms);

        HashSet<string>? locations = null;
        var asked = new List<string>();
        if (raw.Locations.Count > 0)
        {
            locations = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var unknown = raw.Locations.Where(n => !index.TryFind(n, out _)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            if (unknown.Count > 0) throw UnknownLocations(unknown, index);   // all of them at once, so one retry can fix them all
            foreach (var name in raw.Locations)
            {
                index.TryFind(name, out var canonical);
                asked.Add(canonical);
                locations.UnionWith(index.Subtree(canonical));          // a region means everything inside it
            }
        }
        return new ResolvedRequest(include, avoid, locations, raw.MaxPricePerPerson, index) { AskedLocations = asked };
    }

    private static List<CanonicalTerm> ResolveTerms(IReadOnlyList<string> words, List<VocabularyTerm> terms)
    {
        var result = new List<CanonicalTerm>();
        foreach (var word in words)
        {
            var hit = terms.FirstOrDefault(t => string.Equals(t.Term, word.Trim(), StringComparison.OrdinalIgnoreCase));
            if (hit is null)
                throw new RequestValueException(RequestErrors.UnknownValue,
                    $"Unknown value '{Clip(word)}'. Valid values: " + string.Join(", ", terms.OrderBy(t => t.Term, StringComparer.Ordinal).Select(t => $"{t.Term} ({t.Description.ToLowerInvariant()})")) + ".");
            if (!result.Any(c => c.Term == hit.Term)) result.Add(new CanonicalTerm(hit.Term, hit.Kind));
        }
        return result;
    }

    private static RequestValueException UnknownLocations(IReadOnlyList<string> names, LocationIndex index)
    {
        var near = names.SelectMany(n => index.Suggest(n)).Distinct().ToList();
        var message = $"Unknown location{(names.Count > 1 ? "s" : "")} " + string.Join(", ", names.Select(n => $"'{Clip(n)}'")) + ". "
                      + (near.Count > 0 ? "Did you mean: " + string.Join(", ", near) + "? " : "")
                      + "Top-level regions: " + string.Join(", ", index.TopLevel) + ". Any region, country or town inside them also works.";
        return new RequestValueException(RequestErrors.UnknownLocation, message);
    }

    private static string Clip(string s) => s.Length <= 40 ? s : s[..40] + "…";
}
