namespace Bank.Startup;

/// <summary>
/// TEST ENVIRONMENT ONLY. Lets the travel portal's developer view get a token for one of the two demo members without their password.
/// Off unless Bank:TestMemberTokens is set. Even then: only the portal (it must prove itself with its client secret), and only these two.
/// Nobody else's account, including anyone who signs up, can be reached this way.
/// </summary>
public static class TestMembers
{
    public const string GrantType = "urn:travel:test-member";   // our own OAuth "grant type": a custom way of asking for a token

    public static bool Enabled(IConfiguration config) => config.GetValue("Bank:TestMemberTokens", false);

    public static string? UserId(string? name) => name switch
    {
        "alice" => DatabaseSeeder.AliceId,
        "bob" => DatabaseSeeder.BobId,
        _ => null,
    };
}
