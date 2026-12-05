namespace Portal;

/// <summary>Everything the portal needs to know, from configuration. Secrets arrive as environment variables, never from the repo.</summary>
public class PortalOptions
{
    public string BankIssuer { get; set; } = "";       // where members sign in
    public string ClientSecret { get; set; } = "";     // proves to the bank that it is really the portal redeeming a code
    public string PlatformUrl { get; set; } = "";      // must be reachable from the INTERNET: OpenAI calls its /mcp
    public string OpenAiApiKey { get; set; } = "";
    public string Model { get; set; } = "gpt-5.4-mini-2026-03-17";
    // The demo is public and the logins are published, so these protect the OpenAI credit.
    public int MessagesPerDay { get; set; } = 150;     // everyone together
    public int MessagesPerMinute { get; set; } = 6;    // per visitor address
    public int DeveloperPerMinute { get; set; } = 20;   // higher: replaying a case sends its messages one after another
    public int MaxMessageLength { get; set; } = 500;
    public int DeveloperCallsPerDay { get; set; } = 150;   // the developer view's own allowance, "why" questions included

    // Saved cases: a private Blob container in the cloud; with no address, a local folder (development).
    public string CasesContainerUrl { get; set; } = "";
    public string CasesFolder { get; set; } = Path.Combine(Path.GetTempPath(), "travel-cases");

    /// <summary>The models the developer view offers, with list prices (US dollars per million tokens, December 2026) for the cost ESTIMATE.</summary>
    public static readonly IReadOnlyList<ModelPrice> Models =
    [
        new("gpt-5.4-nano-2026-03-17", 0.20m, 0.02m, 1.25m),
        new("gpt-5.4-mini-2026-03-17", 0.75m, 0.075m, 4.50m),
        new("gpt-5.4-2026-03-05", 2.50m, 0.25m, 15.00m),
    ];

    public static ModelPrice? Price(string model) => Models.FirstOrDefault(m => m.Id == model);

    public static decimal Cost(string model, Chat.Usage u) => Price(model) is { } p
        ? ((u.Input - u.Cached) * p.Input + u.Cached * p.CachedInput + u.Output * p.Output) / 1_000_000m : 0;
}

public record ModelPrice(string Id, decimal Input, decimal CachedInput, decimal Output);
