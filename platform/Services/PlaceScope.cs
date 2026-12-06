using Microsoft.EntityFrameworkCore;
using Platform.Data;
using Platform.Decisions;
using Platform.Intake.Request;

namespace Platform.Services;

/// <summary>
/// What the two local-knowledge lookups share: reading the location tree, turning the model's place names into a set of towns, and the
/// "unknown place" message that TEACHES (it lists what would have worked). Matching is exact apart from case; nothing is guessed.
/// </summary>
internal static class PlaceScope
{
    public static async Task<LocationIndex> LoadIndexAsync(PlatformDb db, CancellationToken ct) =>
        new((await db.Locations.AsNoTracking().ToListAsync(ct)).Select(l => (l.Name, l.Parent)));

    /// <summary>Every place named, and everything inside it. Throws the teaching error if any name is unknown (all of them at once, so one retry fixes them all).</summary>
    public static HashSet<string> Resolve(IEnumerable<string> asked, LocationIndex index, IEnumerable<string> townsWithData, Action<string>? onEmpty = null)
    {
        var scope = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var names = asked.ToList();
        var unknown = names.Where(n => !index.TryFind(n, out _)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (unknown.Count > 0) throw Unknown(unknown, index, townsWithData);
        var withData = townsWithData.ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var name in names)
        {
            index.TryFind(name, out var canonical);
            var inside = index.Subtree(canonical).Where(withData.Contains).ToList();
            if (inside.Count == 0) onEmpty?.Invoke(canonical);
            scope.UnionWith(inside);
        }
        return scope;
    }

    private static RequestValueException Unknown(IReadOnlyList<string> names, LocationIndex index, IEnumerable<string> withData)
    {
        var near = names.SelectMany(n => index.Suggest(n)).Distinct().ToList();
        return new RequestValueException(RequestErrors.UnknownLocation,
            $"Unknown place{(names.Count > 1 ? "s" : "")} " + string.Join(", ", names.Select(n => $"'{Clip(n)}'")) + ". "
            + (near.Count > 0 ? "Did you mean: " + string.Join(", ", near) + "? " : "")
            + "Towns with data: " + NameList(withData) + ". Top-level regions: " + string.Join(", ", index.TopLevel) + ".");
    }

    public static string NameList(IEnumerable<string> names) => names.Any() ? string.Join(", ", names.Order(StringComparer.Ordinal)) : "none loaded";

    /// <summary>Shortens text from the model before it is quoted back in a message.</summary>
    public static string Clip(string? s) => s is null ? "" : s.Length <= 40 ? s : s[..40] + "…";
}
