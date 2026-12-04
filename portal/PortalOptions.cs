namespace Portal;

/// <summary>Everything the portal needs to know, from configuration. Secrets arrive as environment variables, never from the repo.</summary>
public class PortalOptions
{
    public string BankIssuer { get; set; } = "";       // where members sign in
    public string ClientSecret { get; set; } = "";     // proves to the bank that it is really the portal redeeming a code
    public string PlatformUrl { get; set; } = "";      // must be reachable from the INTERNET: OpenAI calls its /mcp
    public string OpenAiApiKey { get; set; } = "";
    public string Model { get; set; } = "gpt-5.4-mini";
    // The demo is public and the logins are published, so these protect the OpenAI credit.
    public int MessagesPerDay { get; set; } = 150;     // everyone together
    public int MessagesPerMinute { get; set; } = 6;    // per visitor address
    public int MaxMessageLength { get; set; } = 500;
}
