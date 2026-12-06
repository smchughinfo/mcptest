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
    public const string Regions = "{regions}";
    public const string EventKinds = "{eventKinds}";
    public const string EventPlaces = "{eventPlaces}";   // towns that have event data right now
    public const string Places = "{places}";             // towns that have climate numbers

    /// <summary>A copy of the tool with the current words filled in. (The original is shared by every request, so it is never changed.)</summary>
    public static async Task<Tool> FillAsync(Tool tool, PlatformDb db, CancellationToken ct)
    {
        var terms = await db.Terms.AsNoTracking().Where(t => t.Kind == TermKinds.Component || t.Kind == TermKinds.Tag).ToListAsync(ct);
        var places = await db.Locations.AsNoTracking().ToListAsync(ct);
        var termText = string.Join(", ", terms.OrderBy(t => t.Kind, StringComparer.Ordinal).ThenBy(t => t.Term, StringComparer.Ordinal)
            .Select(t => $"{t.Term} ({t.Description.ToLowerInvariant()})"));
        var regionText = string.Join(", ", new LocationIndex(places.Select(p => (p.Name, p.Parent))).TopLevel);

        var kinds = await db.Terms.AsNoTracking().Where(t => t.Kind == TermKinds.Event).ToListAsync(ct);
        var kindText = string.Join(", ", kinds.OrderBy(t => t.Term, StringComparer.Ordinal).Select(t => $"{t.Term} ({t.Description.ToLowerInvariant()})"));
        var withEvents = await db.EventRuns.AsNoTracking().Select(r => r.Location).Distinct().ToListAsync(ct);
        var eventPlaceText = withEvents.Count == 0 ? "none loaded" : string.Join(", ", withEvents.Order(StringComparer.Ordinal));
        var townText = string.Join(", ", places.Where(p => p.Kind == LocationKinds.Place).Select(p => p.Name).Order(StringComparer.Ordinal));

        var json = JsonSerializer.Serialize(tool, McpJsonUtilities.DefaultOptions)
            .Replace(Terms, Escape(termText)).Replace(Regions, Escape(regionText)).Replace(EventKinds, Escape(kindText))
            .Replace(EventPlaces, Escape(eventPlaceText)).Replace(Places, Escape(townText));
        return JsonSerializer.Deserialize<Tool>(json, McpJsonUtilities.DefaultOptions)!;
    }

    private static string Escape(string text) => JsonSerializer.Serialize(text)[1..^1];   // safe to drop inside a JSON string
}
