using Portal.Dev;

namespace Portal.Cases;

/// <summary>What the conversation on screen is, at the moment Save is pressed.</summary>
public record SaveRequest(string Title, string Description, string Member, string Model, IReadOnlyList<DevTurn> Turns,
    string? CaseId, string? ReplayOfId, int Attempt, int Attempts, string? StubId);

public class CaseRuleException(string message) : Exception(message);

/// <summary>
/// The rules for how saved cases relate to each other, as plain code with no storage: given what exists and what is being saved,
/// which documents must be written. A "family" is a case and everything that branched from it.
/// </summary>
public static class CaseFamilies
{
    public static string RootOf(IReadOnlyDictionary<string, SavedCase> all, string id)
    {
        var seen = new HashSet<string>();
        while (all.TryGetValue(id, out var c) && c.ParentId is { } parent && all.ContainsKey(parent) && seen.Add(id)) id = parent;
        return id;
    }

    public static List<SavedCase> Family(IReadOnlyDictionary<string, SavedCase> all, string id)
    {
        var root = RootOf(all, id);
        return all.Values.Where(c => RootOf(all, c.Id) == root).OrderBy(c => c.CreatedAt).ThenBy(c => c.Id).ToList();
    }

    /// <summary>How many turns, from the start, are the very same turns (not merely the same words).</summary>
    public static int SharedTurns(IReadOnlyList<DevTurn> a, IReadOnlyList<DevTurn> b)
    {
        var n = 0;
        while (n < a.Count && n < b.Count && a[n].Id == b[n].Id) n++;
        return n;
    }

    /// <summary>Returns the documents to write; the first one is the case that was saved.</summary>
    public static List<SavedCase> Save(IReadOnlyDictionary<string, SavedCase> all, SaveRequest save, DateTimeOffset now, Func<string> newId)
    {
        if (save.Turns.Count == 0) throw new CaseRuleException("There is nothing to save yet.");
        var fresh = new SavedCase
        {
            Id = newId(), Title = save.Title, Description = save.Description, Member = save.Member, Model = save.Model,
            CreatedAt = now, Turns = save.Turns.ToList(),
        };

        // 1. Rerunning a "needs rerun" subtest fills that entry in.
        if (save.StubId is { } stubId && all.TryGetValue(stubId, out var stub) && stub.Stub)
        {
            var parent = stub.ParentId is { } p && all.TryGetValue(p, out var found) ? found : null;
            var shared = parent is null ? 0 : SharedTurns(parent.Turns, save.Turns);
            if (parent is not null && shared == save.Turns.Count) throw new CaseRuleException("Send the message first: there is nothing new to save.");
            return [fresh with { Id = stub.Id, ParentId = stub.ParentId, ForkTurn = shared, CreatedAt = stub.CreatedAt }];
        }

        // 2. A replay on another model takes the old family's place. The old family is archived, and each of its other cases comes back
        //    as an empty "needs rerun" entry: nothing claims a conversation that never happened with the new model.
        if (save.ReplayOfId is { } oldId && all.TryGetValue(oldId, out var replayed) && replayed.Model != save.Model)
        {
            var replacement = fresh with { Attempt = save.Attempt, Attempts = save.Attempts };
            var write = new List<SavedCase> { replacement };
            foreach (var old in Family(all, oldId))
            {
                write.Add(old with { Archived = true });
                if (old.Id == oldId || old.Hidden || old.Archived) continue;
                var message = old.Stub ? old.SendMessage : old.Turns.Count > 0 ? old.Turns[Math.Min(old.ForkTurn, old.Turns.Count - 1)].Message : null;
                write.Add(new SavedCase
                {
                    Id = newId(), Title = old.Title, Description = old.Description, Member = old.Member, Model = save.Model,
                    ParentId = replacement.Id, ForkTurn = Math.Min(old.ForkTurn, replacement.Turns.Count), CreatedAt = now, Stub = true, SendMessage = message,
                });
            }
            return write;
        }

        // 3. Otherwise: a branch of the case it came from, or a new family.
        if (save.CaseId is { } sourceId && all.TryGetValue(sourceId, out var source))
        {
            var shared = SharedTurns(source.Turns, save.Turns);
            if (shared == save.Turns.Count) throw new CaseRuleException("Nothing new since this was saved.");
            return [fresh with { ParentId = source.Id, ForkTurn = shared }];
        }
        return [fresh];
    }
}
