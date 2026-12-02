using Microsoft.Extensions.Options;

namespace Platform.Auth;

/// <summary>Who is calling: derived ONLY from the validated token. No tool argument can name a member or a bank.</summary>
public record CallerIdentity(string Issuer, string Subject, string PartnerId);

public class CallerAccessor(IHttpContextAccessor http, IOptions<AuthOptions> options)
{
    public CallerIdentity Current()
    {
        var user = http.HttpContext?.User ?? throw new InvalidOperationException("No authenticated caller.");
        var iss = user.FindFirst("iss")?.Value;
        var sub = user.FindFirst("sub")?.Value;
        var trusted = options.Value.Issuers.FirstOrDefault(i => i.Issuer == iss);
        if (iss is null || sub is null || trusted is null) throw new InvalidOperationException("Token has no usable identity.");
        return new CallerIdentity(iss, sub, trusted.PartnerId);
    }
}
