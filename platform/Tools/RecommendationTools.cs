using System.ComponentModel;
using System.Text.RegularExpressions;
using ModelContextProtocol;
using ModelContextProtocol.Server;
using Platform.Auth;
using Platform.Domain;
using Platform.Services;

namespace Platform.Tools;

/// <summary>
/// The platform's ONE MCP tool. One is enough because everything else the agent might want to say (who the
/// member is, which partner they belong to) comes from the validated token, not from arguments. There is
/// nothing left to choose, so there is nothing to misuse.
/// </summary>
[McpServerToolType]
public partial class RecommendationTools(CallerAccessor caller, IRecommendationService service)
{
    [McpServerTool(Name = "get_recommendations", ReadOnly = true)]
    [Description("Get travel recommendations for the signed-in member. Both arguments are optional preferences that can only narrow the results; partner rules always apply.")]
    public async Task<RecommendationResult> GetRecommendations(
        [Description("Optional. Only return offers in these destinations or categories, e.g. [\"Alaska\", \"cruise\"].")] string[]? categories = null,
        [Description("Optional. Maximum price per person in USD.")] int? maxPricePerPerson = null,
        CancellationToken ct = default)
    {
        // Tool inputs are untrusted (they may come from a model that was itself fed untrusted text): validate everything.
        categories ??= [];
        if (categories.Length > 10) throw new McpException("At most 10 categories.");
        if (categories.Any(c => c is null || !CategoryPattern().IsMatch(c))) throw new McpException("Categories must be 1-40 letters, digits, spaces, '&' or '-'.");
        if (maxPricePerPerson is < 1 or > 100_000) throw new McpException("maxPricePerPerson must be between 1 and 100000.");

        return await service.GetAsync(caller.Current(), new RecommendationRequest(categories, maxPricePerPerson), ct);
    }

    [GeneratedRegex(@"^[A-Za-z0-9 &\-]{1,40}$")]
    private static partial Regex CategoryPattern();
}
