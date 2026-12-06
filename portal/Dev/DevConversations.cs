using System.Collections.Concurrent;

namespace Portal.Dev;

public class DevConversation
{
    public string Run { get; private set; } = NewId();
    public List<DevTurn> Turns { get; } = [];
    public string? CaseId { get; set; }          // the saved case this was opened from or saved as
    public string? ReplayOfId { get; set; }      // set while replaying a case's messages on another model
    public string? StubId { get; set; }          // set while rerunning a "needs rerun" entry
    public int Attempt { get; set; }
    public bool Unsaved { get; set; }
    public SemaphoreSlim Gate { get; } = new(1, 1);
    public DateTimeOffset Used { get; set; } = DateTimeOffset.UtcNow;

    public static string NewId() => Guid.NewGuid().ToString("N")[..12];
}

/// <summary>Developer conversations, one per browser and member, in memory. Bounded; gone when the app sleeps unless saved (Cases/).</summary>
public class DevConversations
{
    private const int MaxConversations = 200;
    public const int MaxTurns = 30;
    private readonly ConcurrentDictionary<(string Browser, string Member), DevConversation> _all = new();
    private readonly ConcurrentDictionary<(string Browser, string CaseId), int> _replays = new();

    public DevConversation Get(string browser, string member)
    {
        var found = _all.GetOrAdd((browser, member), _ => new DevConversation());
        found.Used = DateTimeOffset.UtcNow;
        foreach (var old in _all.OrderByDescending(p => p.Value.Used).Skip(MaxConversations).ToList()) _all.TryRemove(old.Key, out _);
        return found;
    }

    public DevConversation Replace(string browser, string member, DevConversation conversation)
    {
        _all[(browser, member)] = conversation;
        return Get(browser, member);
    }

    public int Attempts(string browser, string caseId) => _replays.GetValueOrDefault((browser, caseId));

    /// <summary>How many times this browser has replayed this case, counting this one: for "kept attempt n of m".</summary>
    public int NextAttempt(string browser, string caseId) => _replays.AddOrUpdate((browser, caseId), 1, (_, n) => n + 1);
}
