using Microsoft.EntityFrameworkCore;
using ModelContextProtocol;
using ModelContextProtocol.Protocol;
using Platform.Data;
using Platform.Decisions;
using Platform.Domain;
using System.Text.Json;

namespace Platform.Intake.Request;

/// <summary>
/// The words the MODEL is shown in the tool's description. The [Description] attributes on the tool must be fixed text, so they hold
/// placeholders, and each time the model asks what tools exist we fill them in from the same tables that check its arguments.
/// What it is told and what is accepted therefore cannot differ: a new term or region is a row, with no redeploy.
/// </summary>
public static class ModelVocabulary
{
    public const string Terms = "{terms}";
    public const string LocationTree = "{locationTree}"; // every place we know, with its parents: "Canada (Ontario (Niagara Falls)), ..."
    public const string EventKinds = "{eventKinds}";
    public const string EventPlaces = "{eventPlaces}";   // the same tree, only the towns that have event data right now
    public const string Places = "{places}";             // the same tree, only the towns that have climate numbers

    /// <summary>A copy of the tool with the current words filled in. (The original is shared by every request, so it is never changed.)</summary>
    public static async Task<Tool> FillAsync(Tool tool, PlatformDb db, CancellationToken ct)
    {
        var terms = await db.Terms.AsNoTracking().Where(t => t.Kind == TermKinds.Component || t.Kind == TermKinds.Tag).ToListAsync(ct);
        var places = await db.Locations.AsNoTracking().ToListAsync(ct);
        var termText = string.Join(", ", terms.OrderBy(t => t.Kind, StringComparer.Ordinal).ThenBy(t => t.Term, StringComparer.Ordinal)
            .Select(t => $"{t.Term} ({t.Description.ToLowerInvariant()})"));
        var treeText = Tree(places, _ => true);

        var kinds = await db.Terms.AsNoTracking().Where(t => t.Kind == TermKinds.Event).ToListAsync(ct);
        var kindText = string.Join(", ", kinds.OrderBy(t => t.Term, StringComparer.Ordinal).Select(t => $"{t.Term} ({t.Description.ToLowerInvariant()})"));
        var withEvents = await db.EventRuns.AsNoTracking().Select(r => r.Location).Distinct().ToListAsync(ct);
        var eventPlaceText = withEvents.Count == 0 ? "none loaded" : Tree(places, p => withEvents.Contains(p.Name));
        var townText = Tree(places, p => p.Kind == LocationKinds.Place);

        var json = JsonSerializer.Serialize(tool, McpJsonUtilities.DefaultOptions)
            .Replace(Terms, Escape(termText)).Replace(LocationTree, Escape(treeText)).Replace(EventKinds, Escape(kindText))
            .Replace(EventPlaces, Escape(eventPlaceText)).Replace(Places, Escape(townText));
        return JsonSerializer.Deserialize<Tool>(json, McpJsonUtilities.DefaultOptions)!;
    }

    /// <summary>
    /// The location tree as one line, each parent named once: "Canada (Ontario (Niagara Falls)), USA (Florida (Miami))". A bare town name does
    /// not say which country it is in, and the model has to know that to choose places. A branch is shown only if it holds something wanted.
    /// </summary>
    private static string Tree(IReadOnlyList<Location> all, Func<Location, bool> wanted)
    {
        var children = all.ToLookup(l => l.Parent);
        string? Show(Location node)
        {
            var inside = Level(node.Name);
            if (inside.Length > 0) return $"{node.Name} ({inside})";
            return wanted(node) ? node.Name : null;
        }
        string Level(string? parent) => string.Join(", ", children[parent].OrderBy(c => c.Name, StringComparer.Ordinal).Select(c => Show(c)).Where(s => s is not null));
        return Level(null);
    }

    private static string Escape(string text) => JsonSerializer.Serialize(text)[1..^1];   // safe to drop inside a JSON string
}
