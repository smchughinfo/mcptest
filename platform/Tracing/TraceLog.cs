namespace Platform.Tracing;

/// <summary>
/// The LIVE record of a call: one line each, tied together by the call's id. Only closed-vocabulary words, offer ids, counts and points.
/// No free text (a rejected word is logged only as "rejected"), no reasons, nothing about the member's history.
/// </summary>
public static class TraceLog
{
    public static void Write(ILogger log, RequestTrace t)
    {
        log.LogInformation("xray {Call} call partner={Partner} member={Member} ms={Ms} personalized={Personalized}", t.Id, t.PartnerId, t.Member, t.DurationMs, t.Personalized);
        if (t.Request is { } r)
            log.LogInformation("xray {Call} asked include={Include} avoid={Avoid} locations={Locations} maxPrice={MaxPrice}",
                t.Id, List(r.Include), List(r.Avoid), List(r.Locations), r.MaxPricePerPerson?.ToString() ?? "-");
        if (t.Rules is { } rules)
            log.LogInformation("xray {Call} rules version={Version} cap={Cap} banned={Banned}", t.Id, rules.Version, rules.Cap?.ToString() ?? "none", List(rules.BannedTerms));
        if (t.Pipeline is { } p)
        {
            void Step(Decisions.PipelineStep s) =>
                log.LogInformation("xray {Call} step={Step} in={In} out={Out} dropped={Dropped}", t.Id, s.Name, s.Before, s.After, List(s.Dropped.Select(d => d.Id)));
            // In the order it happens: the filters, the ranking, then the cap (which cuts from the bottom of the ranking).
            foreach (var s in p.Steps.Where(s => s.Name != "cap")) Step(s);
            log.LogInformation("xray {Call} ranked={Ranked}", t.Id, List(p.Ranking.Select(x => $"{x.Id}:{x.Points}")));
            foreach (var s in p.Steps.Where(s => s.Name == "cap")) Step(s);
            log.LogInformation("xray {Call} shown={Shown}", t.Id, List(p.Shown));
        }
        if (t.ErrorCode is not null) log.LogInformation("xray {Call} refused code={Code}", t.Id, t.ErrorCode);
    }

    private static string List(IEnumerable<string> items) => string.Join(",", items) is { Length: > 0 } s ? s : "-";
}
