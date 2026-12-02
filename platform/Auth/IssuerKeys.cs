using System.Security.Cryptography;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;

namespace Platform.Auth;

/// <summary>Public signing keys per trusted issuer. (Step 3 adds the bank's keys, fetched from its OIDC metadata.)</summary>
public class IssuerKeys(IOptions<AuthOptions> options)
{
    private readonly Dictionary<string, SecurityKey> _keys = Load(options.Value);

    public IEnumerable<SecurityKey> For(string? issuer) =>
        issuer is not null && _keys.TryGetValue(issuer, out var key) ? [key] : [];

    private static Dictionary<string, SecurityKey> Load(AuthOptions o)
    {
        var keys = new Dictionary<string, SecurityKey>();
        foreach (var i in o.Issuers.Where(i => i.PublicKeyFile is not null && File.Exists(i.PublicKeyFile)))
        {
            var rsa = RSA.Create();
            rsa.ImportFromPem(File.ReadAllText(i.PublicKeyFile!));
            keys[i.Issuer] = new RsaSecurityKey(rsa) { KeyId = "dev-1" };
        }
        return keys;
    }
}
