using System.Diagnostics;
using Platform.Decisions;
using Platform.Intake.Member;
using Platform.Intake.Partner;
using Platform.Intake.Request;

namespace Platform.Tracing;

/// <summary>The words the model asked with, after validation (all from our closed vocabulary).</summary>
public record TracedRequest(IReadOnlyList<string> Include, IReadOnlyList<string> Avoid, IReadOnlyList<string> Locations, int? MaxPricePerPerson);
public record TracedRules(string PartnerId, int Version, int? Cap, IReadOnlyList<string> BannedTerms);

/// <summary>
/// What happened inside one get_recommendations call: the developer's X-ray. It is filled in as the request goes, and two things read it:
///   * the log (TraceLog.cs), which gets only words, ids, counts and points;
///   * the developer view, which fetches the whole thing (TraceStore.cs), including WHY.
/// It never goes into the tool's reply: the model must not see what was banned.
/// </summary>
public class RequestTrace(string partnerId, string member)
{
    private readonly Stopwatch _clock = Stopwatch.StartNew();

    public string Id { get; } = Guid.NewGuid().ToString("N")[..8];
    public DateTimeOffset At { get; } = DateTimeOffset.UtcNow;
    public string PartnerId { get; } = partnerId;
    public string Member { get; } = member;                       // a short hash, never the raw id
    public long DurationMs { get; private set; }
    public TracedRequest? Request { get; private set; }
    public TracedRules? Rules { get; private set; }
    public bool Personalized { get; private set; }
    public string? Tier { get; private set; }
    public PipelineTrace? Pipeline { get; private set; }
    public string? ErrorCode { get; private set; }
    public string? ErrorDetail { get; private set; }             // developer view only: may quote what the model typed

    public void Asked(ResolvedRequest r) => Request = new(r.Include.Select(t => t.Term).ToList(), r.Avoid.Select(t => t.Term).ToList(), r.AskedLocations, r.MaxPricePerPerson);
    public void Loaded(PartnerRules r) => Rules = new(r.PartnerId, r.Version, r.MaxRecommendations, r.BannedTerms.Select(t => t.Term).Order(StringComparer.Ordinal).ToList());
    public void Loaded(MemberContext? m) { Personalized = m is not null; Tier = m?.Tier; }
    public void Decided(PipelineTrace pipeline) => Pipeline = pipeline;
    public void Failed(string code, string? detail) { ErrorCode = code; ErrorDetail = detail; }
    public void Finish() => DurationMs = _clock.ElapsedMilliseconds;
}
