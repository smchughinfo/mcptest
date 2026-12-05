using System.Text.Json;
using Portal.Cases;
using Portal.Chat;
using Portal.Dev;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Portal.Tests;

public class CaseTests
{
    private static DevTurn Turn(string id, string model = "m1") => new(id, "run", DateTimeOffset.UnixEpoch, "message " + id, model, "", 1,
        new Usage(1, 0, 1, 0), 0, 0, [new DevStep("tool", Call: new ToolCall("get_recommendations", "{}", "[]", null)), new DevStep("reply", "reply " + id)], [], "", null);

    private int _next;
    private readonly Dictionary<string, SavedCase> _all = new();
    private SavedCase Save(string title, DevTurn[] turns, string? from = null, string? replayOf = null, string? stub = null)
    {
        var written = CaseFamilies.Save(_all, new SaveRequest(title, "", "alice", turns.Last().Model, turns, from, replayOf, 2, 3, stub),
            DateTimeOffset.UnixEpoch.AddMinutes(_next), () => "c" + ++_next);
        foreach (var c in written) _all[c.Id] = c;
        return written[0];
    }

    [Fact]
    public void Saving_after_going_back_makes_a_branch_that_knows_where_it_forked()
    {
        var root = Save("root", [Turn("a"), Turn("b")]);
        var branch = Save("branch", [Turn("a"), Turn("x")], from: root.Id);
        Assert.Equal((root.Id, 1), (branch.ParentId, branch.ForkTurn));
        Assert.Equal(root.Id, CaseFamilies.RootOf(_all, branch.Id));
        Assert.Equal(2, branch.Turns.Count);   // a full copy
    }

    [Fact]
    public void There_must_be_something_new_to_save()
    {
        var root = Save("root", [Turn("a"), Turn("b")]);
        Assert.Throws<CaseRuleException>(() => Save("again", [Turn("a"), Turn("b")], from: root.Id));
        Assert.Throws<CaseRuleException>(() => Save("shorter", [Turn("a")], from: root.Id));
    }

    [Fact]
    public void A_replay_on_another_model_archives_the_old_family_and_leaves_empty_subtests_to_rerun()
    {
        var root = Save("root", [Turn("a"), Turn("b")]);
        var branch = Save("branch", [Turn("a"), Turn("x")], from: root.Id);

        var replay = Save("root on m2", [Turn("p", "m2"), Turn("q", "m2")], replayOf: root.Id);

        Assert.True(_all[root.Id].Archived);
        Assert.True(_all[branch.Id].Archived);
        Assert.Equal((2, 3), (replay.Attempt, replay.Attempts));
        var stub = Assert.Single(_all.Values, c => c.Stub);
        Assert.Equal(("branch", replay.Id, 1, "message x", "m2"), (stub.Title, stub.ParentId, stub.ForkTurn, stub.SendMessage, stub.Model));
        Assert.Empty(stub.Turns);              // no answers that never happened

        var rerun = Save("branch", [Turn("p", "m2"), Turn("r", "m2")], from: replay.Id, stub: stub.Id);
        Assert.Equal(stub.Id, rerun.Id);
        Assert.False(_all[stub.Id].Stub);
        Assert.Equal((replay.Id, 1), (rerun.ParentId, rerun.ForkTurn));
    }

    [Fact]
    public async Task A_case_survives_being_written_and_read_back()
    {
        var folder = Directory.CreateTempSubdirectory().FullName;
        try
        {
            using var trace = JsonDocument.Parse("""{"durationMs":3}""");
            var turn = Turn("a") with { OtherTraces = [trace.RootElement.Clone()], Why = "because" };
            var store = new CaseStore(new FolderCaseFiles(folder), NullLogger<CaseStore>.Instance);
            await store.ChangeAsync(_ => [new SavedCase { Id = "c1", Title = "t", Member = "bob", Turns = [turn] }], default);

            var again = (await new CaseStore(new FolderCaseFiles(folder), NullLogger<CaseStore>.Instance).AllAsync(default))["c1"];
            var read = Assert.Single(again.Turns);
            Assert.Equal("because", read.Why);
            Assert.Equal("reply a", read.ForModel().Reply);
            Assert.Equal("{}", Assert.Single(read.ForModel().ToolCalls).Arguments);
            Assert.Equal(3, read.OtherTraces[0].GetProperty("durationMs").GetInt32());
        }
        finally { Directory.Delete(folder, true); }
    }
}
