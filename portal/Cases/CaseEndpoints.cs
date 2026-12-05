using Portal.Dev;

namespace Portal.Cases;

public record SaveBody(string? Member, string? Title, string? Description);
public record CaseRef(string? CaseId, bool Value);
public record ReplayBody(string? CaseId, string? Model);

/// <summary>Saved cases, under /api/dev so they sit behind the same IsDeveloper check.</summary>
public static class CaseEndpoints
{
    public static void MapCaseEndpoints(this RouteGroupBuilder dev)
    {
        dev.MapGet("/cases", (CaseStore store, CancellationToken ct) => Stored(async () =>
        {
            var all = await store.AllAsync(ct);
            return Results.Json(all.Values.OrderByDescending(c => c.CreatedAt).Select(c => new
            {
                c.Id, c.Title, c.Description, c.Member, c.Model, c.ParentId, c.ForkTurn, c.CreatedAt, c.Hidden, c.Archived, c.Stub,
                c.SendMessage, c.Attempt, c.Attempts, turns = c.Turns.Count, rootId = CaseFamilies.RootOf(all, c.Id),
            }));
        }));

        // Saved ONLY here, when Save is pressed.
        dev.MapPost("/cases/save", (HttpContext http, SaveBody body, DevConversations conversations, CaseStore store, CancellationToken ct) => Stored(async () =>
        {
            if (!DevEndpoints.Known(body.Member)) return DevEndpoints.Error(400, "Unknown test member.");
            var title = body.Title?.Trim() ?? "";
            var description = body.Description?.Trim() ?? "";
            if (title.Length is 0 or > 100) return DevEndpoints.Error(400, "A title of 1 to 100 characters is needed.");
            if (description.Length > 1000) return DevEndpoints.Error(400, "The description is limited to 1000 characters.");

            var browser = DevEndpoints.Browser(http);
            var conversation = conversations.Get(browser, body.Member!);
            await conversation.Gate.WaitAsync(ct);
            try
            {
                var turns = conversation.Turns.ToList();
                var attempts = conversation.ReplayOfId is null ? 0 : conversations.Attempts(browser, conversation.ReplayOfId);
                var written = await store.ChangeAsync(all => CaseFamilies.Save(all, new SaveRequest(title, description, body.Member!,
                    turns.LastOrDefault()?.Model ?? "", turns, conversation.CaseId, conversation.ReplayOfId, conversation.Attempt, attempts,
                    conversation.StubId), DateTimeOffset.UtcNow, DevConversation.NewId), ct);
                (conversation.CaseId, conversation.ReplayOfId, conversation.StubId, conversation.Unsaved) = (written[0].Id, null, null, false);
                return await DevEndpoints.ViewAsync(conversation, store, ct);
            }
            finally { conversation.Gate.Release(); }
        }));

        // Open a case as this browser's conversation for its member. A "needs rerun" entry opens as its parent up to the fork.
        dev.MapPost("/cases/open", (HttpContext http, CaseRef body, DevConversations conversations, CaseStore store, CancellationToken ct) => Stored(async () =>
        {
            var all = await store.AllAsync(ct);
            if (body.CaseId is null || !all.TryGetValue(body.CaseId, out var found)) return DevEndpoints.Error(404, "No such case.");
            var conversation = new DevConversation { CaseId = found.Id };
            if (found.Stub)
            {
                conversation.StubId = found.Id;
                conversation.CaseId = found.ParentId;
                if (found.ParentId is not null && all.TryGetValue(found.ParentId, out var parent)) conversation.Turns.AddRange(parent.Turns);   // all of them: the person picks where to send from
            }
            else conversation.Turns.AddRange(found.Turns);
            conversations.Replace(DevEndpoints.Browser(http), found.Member, conversation);
            return Results.Json(new { member = found.Member, model = found.Model });
        }));

        dev.MapPost("/cases/hide", (CaseRef body, CaseStore store, CancellationToken ct) => Stored(async () =>
        {
            await store.ChangeAsync(all => body.CaseId is not null && all.TryGetValue(body.CaseId, out var c)
                ? [c with { Hidden = body.Value }] : throw new CaseRuleException("No such case."), ct);
            return Results.Ok(new { });
        }));

        // Archiving is per family: a replay archives the whole family, and bringing it back brings all of it.
        dev.MapPost("/cases/archive", (CaseRef body, CaseStore store, CancellationToken ct) => Stored(async () =>
        {
            await store.ChangeAsync(all => body.CaseId is not null && all.ContainsKey(body.CaseId)
                ? CaseFamilies.Family(all, body.CaseId).Select(c => c with { Archived = body.Value }).ToList()
                : throw new CaseRuleException("No such case."), ct);
            return Results.Ok(new { });
        }));

        // Start replaying a case's messages on another model: an empty conversation. The page then sends the messages one by one,
        // so the new model builds its own history from its own searches.
        dev.MapPost("/cases/replay", (HttpContext http, ReplayBody body, DevConversations conversations, CaseStore store, CancellationToken ct) => Stored(async () =>
        {
            var all = await store.AllAsync(ct);
            if (body.CaseId is null || !all.TryGetValue(body.CaseId, out var found) || found.Stub) return DevEndpoints.Error(404, "No such case.");
            if (PortalOptions.Price(body.Model ?? "") is null) return DevEndpoints.Error(400, "Unknown model.");
            var browser = DevEndpoints.Browser(http);
            conversations.Replace(browser, found.Member, new DevConversation { ReplayOfId = found.Id, Attempt = conversations.NextAttempt(browser, found.Id) });
            return Results.Json(new { member = found.Member, messages = found.Turns.Select(t => t.Message) });
        }));
    }

    private static async Task<IResult> Stored(Func<Task<IResult>> work)
    {
        try { return await work(); }
        catch (CaseRuleException e) { return DevEndpoints.Error(400, e.Message); }
        catch (Exception e) when (e is Azure.RequestFailedException or Azure.Identity.AuthenticationFailedException or IOException)
        {
            return DevEndpoints.Error(502, "Case storage is unavailable right now.");
        }
    }
}
