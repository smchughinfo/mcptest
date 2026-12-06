using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Platform.Data;
using Platform.Domain;
using System.Text.Json;

namespace Platform.Intake.Partner;

/// <summary>
/// Partner-config intake: fetch the partner's rules (every request: no cache), check them, translate every banned word
/// into OUR vocabulary, and hand back canonical rules. If ANY step cannot be completed the member gets no recommendations:
/// a rule we cannot read or honor is never silently skipped, because skipping a ban means showing something forbidden.
/// </summary>
public class PartnerRulesLoader(IPartnerConfigSource source, PlatformDb db, ILogger<PartnerRulesLoader> log, IOptions<PartnerConfigOptions> options)
{
    private const int MaxWords = 100, MaxWordLength = 60;

    public async Task<PartnerRules> LoadAsync(string partnerId, CancellationToken ct)
    {
        try
        {
            var rules = await LoadCoreAsync(partnerId, ct);
            log.LogInformation("partner rules loaded partner={Partner} version={Version} cap={Cap} bannedTerms={Banned}",
                rules.PartnerId, rules.Version, rules.MaxRecommendations?.ToString() ?? "none", rules.BannedTerms.Count);
            return rules;
        }
        catch (PartnerRulesException e)
        {
            log.LogWarning("partner rules REFUSED partner={Partner} code={Code} detail={Detail}", partnerId, e.Code, e.Detail);
            throw;
        }
    }

    private async Task<PartnerRules> LoadCoreAsync(string partnerId, CancellationToken ct)
    {
        // 1. Fetch (bounded in time; a caller who cancels is not an upstream failure)
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(options.Value.TimeoutMs);
        RawPartnerConfig raw;
        try { raw = await source.GetAsync(partnerId, timeout.Token); }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { throw Unavailable("timed out after " + options.Value.TimeoutMs + " ms"); }
        catch (PartnerConfigUnavailableException e) { throw Unavailable(e.Message); }
        catch (PartnerConfigMalformedException e) { throw Invalid(e.Message); }

        // 2. Check: anything unexpected means we cannot trust it
        if (raw.PartnerId != partnerId) throw Invalid($"asked for '{partnerId}' but the answer is for '{raw.PartnerId}'");   // wrong-partner data
        if (raw.Version is null or < 1) throw Invalid("missing or bad version");
        if (raw.MaxRecommendations is < 1) throw Invalid($"cap must be at least 1 or absent, got {raw.MaxRecommendations}");
        if (raw.ExcludedCategories is null) throw Invalid("missing exclusion list");
        if (raw.ExcludedCategories.Count > MaxWords) throw Invalid($"more than {MaxWords} banned words");
        if (raw.ExcludedCategories.Any(w => string.IsNullOrWhiteSpace(w) || w.Length > MaxWordLength)) throw Invalid("a banned word is blank or too long");

        // 3. Translate every word through THIS partner's contract, exactly (no case folding, no guessing)
        var table = await db.PartnerTermMaps.AsNoTracking().Where(m => m.PartnerId == partnerId)
            .Join(db.Terms, m => m.CanonicalTerm, t => t.Term, (m, t) => new { m.PartnerTerm, t.Term, t.Kind })
            .ToListAsync(ct);
        var byWord = table.ToDictionary(x => x.PartnerTerm, x => new CanonicalTerm(x.Term, x.Kind), StringComparer.Ordinal);
        var unmapped = raw.ExcludedCategories.Where(w => !byWord.ContainsKey(w)).Distinct().ToList();
        if (unmapped.Count > 0)
            throw new PartnerRulesException(PartnerRulesErrors.Unmapped, "Partner rules could not be applied, so no recommendations can be returned.",
                $"partner {partnerId} has no translation for: {string.Join(", ", unmapped.Select(w => JsonSerializer.Serialize(w)))}");

        var banned = raw.ExcludedCategories.Select(w => byWord[w]).ToHashSet();
        var unknownKind = banned.FirstOrDefault(t => !TermKinds.IsOfferWord(t.Kind));
        if (unknownKind is not null) throw Invalid($"canonical term '{unknownKind.Term}' has kind '{unknownKind.Kind}', which the exclusion rules cannot apply");   // refuse, never skip
        return new PartnerRules(partnerId, raw.MaxRecommendations, banned, raw.Version!.Value);
    }

    private static PartnerRulesException Unavailable(string detail) =>
        new(PartnerRulesErrors.Unavailable, "Partner rules are unavailable right now, so no recommendations can be returned.", detail);
    private static PartnerRulesException Invalid(string detail) =>
        new(PartnerRulesErrors.Invalid, "Partner rules could not be validated, so no recommendations can be returned.", detail);
}
