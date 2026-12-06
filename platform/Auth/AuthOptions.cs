namespace Platform.Auth;

/// <summary>Bound from the "Auth" section of appsettings.json (plus env overrides).</summary>
public class AuthOptions
{
    public string Audience { get; set; } = "travel-api";
    public string RequiredScope { get; set; } = "recommendations:read";
    public List<TrustedIssuer> Issuers { get; set; } = [];

    /// <summary>Test only: if set, the app creates a throwaway RSA key pair here and allows minting test tokens.</summary>
    public string? TestKeyDir { get; set; }
}

/// <summary>A token issuer we trust. The partner comes from THIS config, never from a claim in the token.</summary>
public class TrustedIssuer
{
    public string Issuer { get; set; } = "";
    public string PartnerId { get; set; } = "";
    /// <summary>Where to read this issuer's public key from: a PEM file (the test issuer) or a JWKS URL (the bank).</summary>
    public string? PublicKeyFile { get; set; }
    /// <summary>The bank's key set, fetched over the internal network. Separate from <see cref="Issuer"/> on purpose:
    /// the issuer is the public address written into tokens; this is the address THIS container uses to reach the bank.</summary>
    public string? JwksUrl { get; set; }
}
