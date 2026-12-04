using Microsoft.Extensions.Options;

namespace Portal.Chat;

/// <summary>Caps on paid model calls. In memory, so they reset if the app sleeps; it only sleeps when nobody is using it.</summary>
public class Limits(IOptions<PortalOptions> options)
{
    private readonly Dictionary<string, Queue<DateTimeOffset>> _recent = [];
    private DateOnly _day;
    private int _today;

    /// <summary>Counts one message, or returns why it is not allowed.</summary>
    public string? TryTake(string visitor)
    {
        var now = DateTimeOffset.UtcNow;
        lock (_recent)
        {
            var day = DateOnly.FromDateTime(now.UtcDateTime);
            if (day != _day) (_day, _today) = (day, 0);
            if (_today >= options.Value.MessagesPerDay) return "The demo has reached today's message limit. Please come back tomorrow.";

            if (!_recent.TryGetValue(visitor, out var times)) _recent[visitor] = times = new();
            while (times.TryPeek(out var first) && now - first > TimeSpan.FromMinutes(1)) times.Dequeue();
            if (times.Count >= options.Value.MessagesPerMinute) return "Too many messages. Wait a minute and try again.";

            times.Enqueue(now);
            _today++;
            return null;
        }
    }
}
