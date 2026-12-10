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

namespace Platform.Tools;

/// <summary>
/// The platform's main MCP tool (the two local-knowledge tools are next to it, see LocalKnowledgeTools). Who the member is and which partner
/// they belong to come from the validated token, never from arguments, so there is nothing identity-like to choose or misuse.
///
/// DESIGN PRINCIPLE: code the things that must never vary (identity, bans, the cap, closed vocabularies, the final safety check) and
/// leave language, intent, phrasing and planning to the model. The model has had the whole conversation with the member; we have one call.
/// So the arguments are a closed, typed vocabulary the model CHOOSES from (it is good at that), a mistake teaches instead of vanishing,
/// and we never try to out-guess the model with string matching. The model may call as often as it likes with different preferences.
/// </summary>
[McpServerToolType]
public class RecommendationTools(CallerAccessor caller, IRecommendationService service, PartnerRulesLoader partnerRules, MemberContextLoader members, RequestResolver resolver, TraceStore traces, IOptions<TraceOptions> tracing, ILogger<RequestTrace> log)
{
    public const string Name = "get_recommendations";

    [McpServerTool(Name = Name, ReadOnly = true)]
    [Description("Find travel offers for the member making this request (identified by their sign-in, never by an argument). Every argument is an optional preference that narrows the results; none can widen them, and the partner's rules always apply. Results come best match first and never exceed the partner's limit. An empty list is a normal answer: nothing matched, so tell the member plainly and consider relaxing a preference. Only present offers that appear in the result. If the result is an error, no recommendations can be given right now: say so and do not guess.")]
    public async Task<CallToolResult> GetRecommendations(
        [Description("Optional. Kinds of things every offer must contain. Only these values are valid (places are not: use locations): " + ModelVocabulary.Terms + ".")] string[]? include = null,
        [Description("Optional. Kinds of things no offer may contain, for example flight for a member who would rather not fly. Same values as include, never a place. There is no way to exclude a place: to stay out of one, list the places you do want in locations.")] string[]? avoid = null,
        [Description("Optional. Places to consider, at any level: a region, country, state or town (for example Europe, Greece or Santorini). An offer matches if any of its stops is inside one of them. Our places, written parent (what is inside it): " + ModelVocabulary.LocationTree + ". An unknown name returns the names that would work.")] string[]? locations = null,
        [Description("Optional. Maximum price per person in US dollars, as a whole number.")] int? maxPricePerPerson = null,
        CancellationToken ct = default)
    {
        include ??= []; avoid ??= []; locations ??= [];
        ToolInput.CheckList("include", include); ToolInput.CheckList("avoid", avoid); ToolInput.CheckList("locations", locations);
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
            return ToolInput.Reply(await service.GetAsync(who, request, rules, member, ct, trace), isError: false);
        }
        catch (RequestValueException e)
        {
            trace.Failed(e.Code, e.Message);
            return ToolInput.Reply(new { error = new { code = e.Code, message = e.Message }, recommendations = Array.Empty<Recommendation>() }, isError: true);
        }
        catch (PartnerRulesException e)
        {
            trace.Failed(e.Code, e.Detail);
            return ToolInput.Reply(new { error = new { code = e.Code, message = e.Message }, recommendations = Array.Empty<Recommendation>() }, isError: true);
        }
        finally
        {
            // The record of what happened goes to the log (words, ids, points) and, for the developer view, to memory. Never into the reply.
            trace.Finish();
            TraceLog.Write(log, trace);
            if (tracing.Value.Enabled) traces.Add(who, trace);
        }
    }
}
