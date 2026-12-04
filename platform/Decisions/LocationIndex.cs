namespace Platform.Decisions;

/// <summary>
/// The location tree as plain data, with the few questions we ask of it: what is inside a place, what a place sits inside, and (for error
/// messages only) which names are close to a mistyped one. Pure: built from (name, parent) pairs, no database.
/// Matching is exact apart from case. Suggestions are hints for the model, never a way to guess what a member meant.
/// </summary>
public sealed class LocationIndex
{
    private readonly Dictionary<string, string> _canonical = new(StringComparer.OrdinalIgnoreCase);   // any case -> the canonical name
    private readonly Dictionary<string, string?> _parent = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, List<string>> _children = new(StringComparer.OrdinalIgnoreCase);

    public static LocationIndex Empty { get; } = new([]);

    public LocationIndex(IEnumerable<(string Name, string? Parent)> nodes)
    {
        foreach (var (name, parent) in nodes) { _canonical[name] = name; _parent[name] = parent; }
        foreach (var (name, parent) in nodes)
            if (parent is not null) { if (!_children.TryGetValue(parent, out var kids)) _children[parent] = kids = []; kids.Add(name); }
    }

    public IReadOnlyList<string> TopLevel => _parent.Where(p => p.Value is null).Select(p => _canonical[p.Key]).OrderBy(n => n, StringComparer.Ordinal).ToList();

    public bool TryFind(string name, out string canonical) => _canonical.TryGetValue(name.Trim(), out canonical!);

    /// <summary>The place and everything inside it (lower-case names, for case-free comparison).</summary>
    public IReadOnlySet<string> Subtree(string canonical)
    {
        var result = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var queue = new Queue<string>(); queue.Enqueue(canonical);
        while (queue.Count > 0)
        {
            var n = queue.Dequeue();
            if (!result.Add(n)) continue;                                   // also protects against a cycle
            if (_children.TryGetValue(n, out var kids)) foreach (var k in kids) queue.Enqueue(k);
        }
        return result;
    }

    /// <summary>The stops themselves plus every place that contains them. A stop we do not know is kept as written.</summary>
    public IReadOnlySet<string> ExpandStops(IEnumerable<string> stops)
    {
        var result = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var stop in stops)
        {
            var n = stop; var hops = 0;
            while (n is not null && result.Add(n) && hops++ < 50) n = _parent.TryGetValue(n, out var p) ? p : null;
            if (!_parent.ContainsKey(stop)) result.Add(stop);
        }
        return result;
    }

    /// <summary>Names to offer in an "unknown location" message: places whose name contains the input (or the reverse), else nothing.</summary>
    public IReadOnlyList<string> Suggest(string input, int max = 5)
    {
        var q = input.Trim();
        if (q.Length < 2) return [];
        return _canonical.Values.Where(n => n.Contains(q, StringComparison.OrdinalIgnoreCase) || q.Contains(n, StringComparison.OrdinalIgnoreCase))
            .OrderBy(n => n, StringComparer.Ordinal).Take(max).ToList();
    }
}
