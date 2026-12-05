using Microsoft.Extensions.Options;

namespace Portal.Chat;

/// <summary>
/// Caps on paid model calls. Live chat and the developer view have separate daily allowances, so testing cannot use up the demo.
/// In memory, so they reset if the app sleeps; it only sleeps when nobody is using it.
/// </summary>
public class Limits(IOptions<PortalOptions> options)
{
    private readonly Dictionary<string, Queue<DateTimeOffset>> _recent = [];
    private readonly Dictionary<bool, int> _today = new() { [false] = 0, [true] = 0 };
    private DateOnly _day;

    /// <summary>Counts one message, or returns why it is not allowed.</summary>
    public string? TryTake(string visitor, bool developer = false)
    {
        var now = DateTimeOffset.UtcNow;
        lock (_recent)
        {
            var day = DateOnly.FromDateTime(now.UtcDateTime);
            if (day != _day) { _day = day; _today[false] = _today[true] = 0; }
            if (_today[developer] >= (developer ? options.Value.DeveloperCallsPerDay : options.Value.MessagesPerDay))
                return "The demo has reached today's message limit. Please come back tomorrow.";

            var key = (developer ? "dev:" : "") + visitor;
            if (!_recent.TryGetValue(key, out var times)) _recent[key] = times = new();
            while (times.TryPeek(out var first) && now - first > TimeSpan.FromMinutes(1)) times.Dequeue();
            if (times.Count >= (developer ? options.Value.DeveloperPerMinute : options.Value.MessagesPerMinute)) return "Too many messages. Wait a minute and try again.";

            times.Enqueue(now);
            _today[developer]++;
            return null;
        }
    }
}
