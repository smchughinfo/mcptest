using System.Security.Claims;
using System.Security.Cryptography;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace Platform.Auth;

/// <summary>
/// TEST ONLY, and only where Auth:TestKeyDir is set (the local Docker Compose copy; the cloud deployment leaves it unset, so none of this exists there).
/// Creates a throwaway RSA key pair in the container's volume (never in the repo) and mints test tokens with it, so the no-AI test client can call the
/// platform without the bank: `dotnet Platform.dll mint-token sub=... scope=...`. The platform itself only ever holds the PUBLIC key, exactly as it does for the bank's.
/// </summary>
public static class TestKeys
{
    /// <summary>Dana: a member of the test partner in the member-data service. (Alice belongs to the BANK partner, so a test token for her is a wrong-partner mismatch.)</summary>
    private const string DefaultSubject = "dddddddd-dddd-dddd-dddd-dddddddddddd";

    public static void EnsureKeys(string dir)
    {
        Directory.CreateDirectory(dir);
        var priv = Path.Combine(dir, "private.pem");
        if (File.Exists(priv)) return;
        using var rsa = RSA.Create(2048);
        File.WriteAllText(priv, rsa.ExportPkcs8PrivateKeyPem());
        File.WriteAllText(Path.Combine(dir, "public.pem"), rsa.ExportSubjectPublicKeyInfoPem());
    }

    /// <summary>CLI: mint-token [sub=] [scope=] [aud=] [iss=] [minutes=]. Prints the token. Overrides let tests make bad tokens.</summary>
    public static int RunCli(string[] args, AuthOptions o)
    {
        if (o.TestKeyDir is null) { Console.Error.WriteLine("Dev keys are not enabled (Auth:TestKeyDir)."); return 2; }
        var a = args.Select(x => x.Split('=', 2)).Where(p => p.Length == 2).ToDictionary(p => p[0], p => p[1]);
        var testIssuer = o.Issuers.First();
        var minutes = int.Parse(a.GetValueOrDefault("minutes", "10"));
        var expires = DateTime.UtcNow.AddMinutes(minutes);

        using var rsa = RSA.Create();
        rsa.ImportFromPem(File.ReadAllText(Path.Combine(o.TestKeyDir, "private.pem")));
        var descriptor = new SecurityTokenDescriptor
        {
            Issuer = a.GetValueOrDefault("iss", testIssuer.Issuer),
            Audience = a.GetValueOrDefault("aud", o.Audience),
            Subject = new ClaimsIdentity([new Claim("sub", a.GetValueOrDefault("sub", DefaultSubject)),
                                          new Claim("scope", a.GetValueOrDefault("scope", o.RequiredScope))]),
            NotBefore = minutes < 0 ? expires.AddMinutes(-5) : DateTime.UtcNow,
            Expires = expires,
            SigningCredentials = new SigningCredentials(new RsaSecurityKey(rsa) { KeyId = "test-1" }, SecurityAlgorithms.RsaSha256),
        };
        Console.WriteLine(new JsonWebTokenHandler().CreateToken(descriptor));
        return 0;
    }
}
