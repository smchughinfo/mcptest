using Portal.Dev;

namespace Portal.Cases;

/// <summary>
/// A saved test case: one JSON document. A full copy of its turns (nothing is shared between files, so nothing can break by deleting another),
/// plus where it branched from. It never contains a token.
/// </summary>
public record SavedCase
{
    public required string Id { get; init; }
    public string Title { get; init; } = "";
    public string Description { get; init; } = "";
    public string Member { get; init; } = "";
    public string Model { get; init; } = "";
    public string? ParentId { get; init; }          // the case this one branched from
    public int ForkTurn { get; init; }              // how many turns it shares with the parent
    public DateTimeOffset CreatedAt { get; init; }
    public bool Hidden { get; init; }               // "deleted": recoverable
    public bool Archived { get; init; }             // superseded by a replay on another model: recoverable
    public bool Stub { get; init; }                 // a subtest waiting to be rerun: has a message to send and no answers
    public string? SendMessage { get; init; }
    public int Attempt { get; init; }               // for a model replay: "kept attempt n of m"
    public int Attempts { get; init; }
    public IReadOnlyList<DevTurn> Turns { get; init; } = [];
}
