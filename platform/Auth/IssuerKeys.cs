using System.Security.Cryptography;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Tokens;

namespace Platform.Auth;

/// <summary>
/// Public signing keys per trusted issuer: a local PEM file (the test issuer) or a JWKS URL (the bank).
/// Remote key sets are fetched lazily, cached, and refreshed (rate-limited) when a token names a key we don't have,
/// which is how the bank can rotate its signing key without us redeploying. If the bank is unreachable we keep
/// using cached keys; with no cached keys we fail closed (no keys = no valid tokens).
/// </summary>
public class IssuerKeys
{
    private readonly Dictionary<string, SecurityKey> _fileKeys = [];
    private readonly Dictionary<string, ConfigurationManager<JsonWebKeySet>> _remote = [];
    private readonly ILogger<IssuerKeys> _log;

    public IssuerKeys(IOptions<AuthOptions> options, ILogger<IssuerKeys> log)
    {
        _log = log;
        var http = new HttpDocumentRetriever(new HttpClient { Timeout = TimeSpan.FromSeconds(5) }) { RequireHttps = false };   // the bank is reached over the internal network, without TLS
        foreach (var i in options.Value.Issuers)
        {
            if (i.PublicKeyFile is not null && File.Exists(i.PublicKeyFile))
            {
                var rsa = RSA.Create();
                rsa.ImportFromPem(File.ReadAllText(i.PublicKeyFile));
                _fileKeys[i.Issuer] = new RsaSecurityKey(rsa) { KeyId = "test-1" };
            }
            else if (i.JwksUrl is not null)
                _remote[i.Issuer] = new ConfigurationManager<JsonWebKeySet>(i.JwksUrl, new JwksRetriever(), http);
        }
    }

    public IEnumerable<SecurityKey> For(string? issuer, string? kid)
    {
        if (issuer is null) return [];
        if (_fileKeys.TryGetValue(issuer, out var key)) return [key];
        if (!_remote.TryGetValue(issuer, out var manager)) return [];
        try
        {
            var keys = Match(manager.GetConfigurationAsync(CancellationToken.None).GetAwaiter().GetResult(), kid);
            if (keys.Count == 0)                       // unknown key id: the issuer may have rotated keys
            {
                manager.RequestRefresh();
                keys = Match(manager.GetConfigurationAsync(CancellationToken.None).GetAwaiter().GetResult(), kid);
            }
            return keys;
        }
        catch (Exception e)
        {
            _log.LogWarning("Could not load signing keys for {Issuer}: {Error}", issuer, e.GetType().Name);
            return [];
        }
    }

    private static List<SecurityKey> Match(JsonWebKeySet set, string? kid) =>
        set.GetSigningKeys().Where(k => kid is null || k.KeyId == kid).ToList();

    private class JwksRetriever : IConfigurationRetriever<JsonWebKeySet>
    {
        public async Task<JsonWebKeySet> GetConfigurationAsync(string address, IDocumentRetriever retriever, CancellationToken cancel) =>
            new JsonWebKeySet(await retriever.GetDocumentAsync(address, cancel));
    }
}
