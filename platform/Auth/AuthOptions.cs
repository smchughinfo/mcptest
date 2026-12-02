namespace Platform.Auth;

/// <summary>Bound from the "Auth" section of appsettings.json (plus env overrides).</summary>
public class AuthOptions
{
    public string Audience { get; set; } = "travel-api";
    public string RequiredScope { get; set; } = "recommendations:read";
    public List<TrustedIssuer> Issuers { get; set; } = [];

    /// <summary>Dev only: if set, the app creates a throwaway RSA key pair here and allows minting test tokens.</summary>
    public string? DevKeyDir { get; set; }
}

/// <summary>A token issuer we trust. The partner comes from THIS config, never from a claim in the token.</summary>
public class TrustedIssuer
{
    public string Issuer { get; set; } = "";
    public string PartnerId { get; set; } = "";
    public string? PublicKeyFile { get; set; }
}
