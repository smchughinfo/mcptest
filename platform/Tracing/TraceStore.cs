using Platform.Auth;

namespace Platform.Tracing;

/// <summary>
/// Holds recent traces in memory for the developer view, filed under the member whose token made the call. Short-lived and bounded:
/// nothing is written to disk here. Taking a member's traces removes them. Only used when Trace:Enabled is set.
/// </summary>
public class TraceStore(TimeProvider clock)
{
    public const int PerMember = 20;
    public static readonly TimeSpan KeepFor = TimeSpan.FromMinutes(15);

    private readonly Dictionary<(string Issuer, string Subject), List<RequestTrace>> _byMember = new();
    private readonly Lock _gate = new();

    public void Add(CallerIdentity who, RequestTrace trace)
    {
        lock (_gate)
        {
            DropOld();
            if (!_byMember.TryGetValue((who.Issuer, who.Subject), out var list)) _byMember[(who.Issuer, who.Subject)] = list = [];
            list.Add(trace);
            if (list.Count > PerMember) list.RemoveAt(0);
        }
    }

    /// <summary>The caller's own traces, oldest first. The key comes from the token, so nobody can ask for someone else's.</summary>
    public IReadOnlyList<RequestTrace> Take(CallerIdentity who)
    {
        lock (_gate)
        {
            DropOld();
            return _byMember.Remove((who.Issuer, who.Subject), out var list) ? list : [];
        }
    }

    private void DropOld()
    {
        var cutoff = clock.GetUtcNow() - KeepFor;
        foreach (var key in _byMember.Keys.ToList())
        {
            _byMember[key].RemoveAll(t => t.At < cutoff);
            if (_byMember[key].Count == 0) _byMember.Remove(key);
        }
    }
}
