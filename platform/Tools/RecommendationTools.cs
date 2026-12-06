using ModelContextProtocol;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using Platform.Auth;
using Platform.Domain;
using Platform.Intake.Member;
using Platform.Intake.Partner;
using Platform.Intake.Request;
using Microsoft.Extensions.Options;
using Platform.Services;
using Platform.Tracing;
using System.ComponentModel;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Platform.Tools;

/// <summary>
/// The platform's ONE MCP tool. One is enough because everything else the agent might want to say (who the member is, which partner
/// they belong to) comes from the validated token, not from arguments. There is nothing left to choose, so nothing to misuse.
///
/// DESIGN PRINCIPLE: code the things that must never vary (identity, bans, the cap, closed vocabularies, the final safety check) and
/// leave language, intent, phrasing and planning to the model. The model has had the whole conversation with the member; we have one call.
/// So the arguments are a closed, typed vocabulary the model CHOOSES from (it is good at that), a mistake teaches instead of vanishing,
/// and we never try to out-guess the model with string matching. The model may call as often as it likes with different preferences.
/// </summary>
[McpServerToolType]
public partial class RecommendationTools(CallerAccessor caller, IRecommendationService service, PartnerRulesLoader partnerRules, MemberContextLoader members, RequestResolver resolver, TraceStore traces, IOptions<TraceOptions> tracing, ILogger<RequestTrace> log)
{
    public const string Name = "get_recommendations";

    [McpServerTool(Name = Name, ReadOnly = true)]
    [Description("Find travel offers for the member making this request (identified by their sign-in, never by an argument). Every argument is an optional preference that narrows the results; none can widen them, and the partner's rules always apply. Results come best match first and never exceed the partner's limit. An empty list is a normal answer: nothing matched, so tell the member plainly and consider relaxing a preference. Only present offers that appear in the result. If the result is an error, no recommendations can be given right now: say so and do not guess.")]
    public async Task<CallToolResult> GetRecommendations(
        [Description("Optional. Things every offer must contain. Values: " + ModelVocabulary.Terms + ".")] string[]? include = null,
        [Description("Optional. Things no offer may contain, for example flight for a member who would rather not fly. Same values as include.")] string[]? avoid = null,
        [Description("Optional. Places to consider, at any level: a region, country or town (for example Europe, Greece or Santorini). An offer matches if any of its stops is inside one of them. Regions: " + ModelVocabulary.Regions + ". An unknown name returns the names that would work.")] string[]? locations = null,
        [Description("Optional. Maximum price per person in US dollars, as a whole number.")] int? maxPricePerPerson = null,
        CancellationToken ct = default)
    {
        // Structural checks on untrusted input (the model may itself have been fed untrusted text). Vocabulary mistakes are handled below and TEACH.
        include ??= []; avoid ??= []; locations ??= [];
        foreach (var (name, list) in new[] { ("include", include), ("avoid", avoid), ("locations", locations) })
        {
            if (list.Length > 10) throw new McpException($"At most 10 values in {name}.");
            if (list.Any(v => v is null || !ValuePattern().IsMatch(v))) throw new McpException($"Each value in {name} must be 1-40 letters, digits, spaces, '&', '-' or apostrophes.");
        }
        if (maxPricePerPerson is < 1 or > 100_000) throw new McpException("maxPricePerPerson must be between 1 and 100000.");

        var who = caller.Current();
        var trace = new RequestTrace(who.PartnerId, RecommendationService.MemberRef(who));
        try
        {
            var request = await resolver.ResolveAsync(new RecommendationRequest(include, avoid, locations, maxPricePerPerson), ct);   // teaches on an unknown word
            trace.Asked(request);
            // Intake, then the member, then the rules pipeline. If the partner's rules cannot be loaded, read or honored, the member belongs to
            // another partner, or our own final safety check refuses the result, the member gets NO recommendations and a clear, stable error.
            var rules = await partnerRules.LoadAsync(who.PartnerId, ct);
            trace.Loaded(rules);
            var member = await members.LoadAsync(who, ct);   // refuses a member of another partner; otherwise null if personalization is unavailable
            trace.Loaded(member);
            return Reply(await service.GetAsync(who, request, rules, member, ct, trace), isError: false);
        }
        catch (RequestValueException e)
        {
            trace.Failed(e.Code, e.Message);
            return Reply(new { error = new { code = e.Code, message = e.Message }, recommendations = Array.Empty<Recommendation>() }, isError: true);
        }
        catch (PartnerRulesException e)
        {
            trace.Failed(e.Code, e.Detail);
            return Reply(new { error = new { code = e.Code, message = e.Message }, recommendations = Array.Empty<Recommendation>() }, isError: true);
        }
        finally
        {
            // The record of what happened goes to the log (words, ids, points) and, for the developer view, to memory. Never into the reply.
            trace.Finish();
            TraceLog.Write(log, trace);
            if (tracing.Value.Enabled) traces.Add(who, trace);
        }
    }

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private static CallToolResult Reply(object body, bool isError) =>
        new() { IsError = isError, Content = [new TextContentBlock { Text = JsonSerializer.Serialize(body, Json) }] };

    [GeneratedRegex(@"^[A-Za-z0-9 &'\-]{1,40}$")]
    private static partial Regex ValuePattern();
}
