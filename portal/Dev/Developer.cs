namespace Portal.Dev;

public static class Developer
{
    /// <summary>
    /// Would check a role. This is a test environment, so everyone is a developer: the developer view is open on purpose.
    /// Real life needs this to check a developer role on a signed-in user.
    /// </summary>
    public static bool IsDeveloper(HttpContext _) => true;

    public static readonly string[] Members = ["alice", "bob"];   // the only two the bank will issue test tokens for
}
