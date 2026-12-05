using Microsoft.Extensions.Logging;
using Platform.Auth;
using Platform.Intake.Request;
using Platform.Tracing;
using Xunit;

namespace Platform.Tests;

public class TraceTests
{
    private class Clock : TimeProvider { public DateTimeOffset Now = DateTimeOffset.UtcNow; public override DateTimeOffset GetUtcNow() => Now; }
    private class Lines : ILogger
    {
        public readonly List<string> All = [];
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel level) => true;
        public void Log<TState>(LogLevel l, EventId id, TState state, Exception? e, Func<TState, Exception?, string> format) => All.Add(format(state, e));
    }

    private static readonly CallerIdentity Alice = new("https://bank", "alice", "p"), Bob = new("https://bank", "bob", "p");

    [Fact]
    public void A_member_can_only_take_their_own_traces_and_only_once()
    {
        var store = new TraceStore(new Clock());
        store.Add(Alice, new RequestTrace("p", "a"));
        Assert.Empty(store.Take(Bob));
        Assert.Empty(store.Take(Alice with { Issuer = "https://other" }));
        Assert.Single(store.Take(Alice));
        Assert.Empty(store.Take(Alice));
    }

    [Fact]
    public void Old_traces_are_forgotten_and_each_member_is_bounded()
    {
        var clock = new Clock();
        var store = new TraceStore(clock);
        for (var i = 0; i < TraceStore.PerMember + 5; i++) store.Add(Alice, new RequestTrace("p", "a"));
        Assert.Equal(TraceStore.PerMember, store.Take(Alice).Count);
        store.Add(Alice, new RequestTrace("p", "a"));
        clock.Now += TraceStore.KeepFor + TimeSpan.FromMinutes(1);
        Assert.Empty(store.Take(Alice));
    }

    [Fact]
    public void The_log_never_contains_what_a_rejected_request_said()
    {
        var trace = new RequestTrace("p", "a");
        trace.Failed(RequestErrors.UnknownLocation, "Unknown location 'my secret address'.");
        var log = new Lines();
        TraceLog.Write(log, trace);
        Assert.Contains(log.All, l => l.Contains(RequestErrors.UnknownLocation));
        Assert.DoesNotContain(log.All, l => l.Contains("secret"));
    }
}
