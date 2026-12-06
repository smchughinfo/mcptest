using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using Platform.Auth;
using Platform.Data;
using Platform.Intake.Member;
using Platform.Intake.Partner;
using Platform.Intake.Request;
using Platform.Services;
using Platform.Tools;
using Platform.Tracing;

namespace Platform.Startup;

public static class ServiceRegistration
{
    public const string ReadPolicy = "RecommendationsRead";

    /// <summary>Registers everything the platform needs: database, token validation, the scope policy, MCP.</summary>
    public static void AddPlatformServices(this WebApplicationBuilder builder)
    {
        var auth = builder.Configuration.GetSection("Auth").Get<AuthOptions>() ?? new AuthOptions();
        builder.Services.Configure<AuthOptions>(builder.Configuration.GetSection("Auth"));
        if (auth.TestKeyDir is not null) TestKeys.EnsureKeys(auth.TestKeyDir);   // before IssuerKeys loads the public key

        AddDatabase(builder);
        AddTokenValidation(builder.Services, auth);
        builder.Services.AddHttpContextAccessor();
        builder.Services.AddScoped<CallerAccessor>();
        builder.Services.AddScoped<IRecommendationService, RecommendationService>();
        builder.Services.AddScoped<EventSearch>();
        builder.Services.AddScoped<ClimateLookup>();

        // Partner-config intake: the upstream is reached only through IPartnerConfigSource (read-only) and looked up on every request.
        builder.Services.Configure<PartnerConfigOptions>(builder.Configuration.GetSection("PartnerConfig"));
        builder.Services.AddHttpClient<IPartnerConfigSource, HttpPartnerConfigSource>((sp, c) =>
        {
            var o = sp.GetRequiredService<IOptions<PartnerConfigOptions>>().Value;
            c.BaseAddress = new Uri(o.BaseUrl);
            c.Timeout = TimeSpan.FromMilliseconds(o.TimeoutMs + 1000);   // the loader enforces TimeoutMs; this is only a backstop
        });
        builder.Services.AddScoped<PartnerRulesLoader>();
        builder.Services.AddScoped<RequestResolver>();

        // Member data: read-only, looked up per request, and its failure only costs personalization (see MemberContextLoader).
        builder.Services.Configure<MemberDataOptions>(builder.Configuration.GetSection("MemberData"));
        builder.Services.AddHttpClient<IMemberSource, HttpMemberSource>((sp, c) =>
        {
            var o = sp.GetRequiredService<IOptions<MemberDataOptions>>().Value;
            c.BaseAddress = new Uri(o.BaseUrl);
            c.Timeout = TimeSpan.FromMilliseconds(o.TimeoutMs + 1000);
        });
        builder.Services.AddScoped<MemberContextLoader>();

        // The X-ray: what each call did, kept briefly in memory for the developer view (Tracing/).
        builder.Services.Configure<TraceOptions>(builder.Configuration.GetSection("Trace"));
        builder.Services.AddSingleton(TimeProvider.System);
        builder.Services.AddSingleton<TraceStore>();

        builder.Services.AddMcpServer()
            .WithHttpTransport(o => o.Stateless = true)    // no sessions: every request carries its own token and stands alone
            .WithTools<RecommendationTools>()
            .WithTools<LocalKnowledgeTools>()
            // When the model asks what tools exist, fill the current vocabulary and regions into the description (Intake/Request/ModelVocabulary.cs).
            .WithRequestFilters(filters => filters.AddListToolsFilter(next => async (request, ct) =>
            {
                var result = await next(request, ct);
                var db = request.Services!.GetRequiredService<PlatformDb>();
                // Every tool is named in FillTool on purpose (see there).
                for (var i = 0; i < result.Tools.Count; i++) result.Tools[i] = await FillTool(result.Tools[i], db, ct);
                return result;
            }));
    }

    /// <summary>Every tool is named here on purpose. A new one must be given a case: we refuse rather than guess how to treat it.</summary>
    public static async Task<ModelContextProtocol.Protocol.Tool> FillTool(ModelContextProtocol.Protocol.Tool tool, PlatformDb db, CancellationToken ct) => tool.Name switch
    {
        RecommendationTools.Name => await ModelVocabulary.FillAsync(tool, db, ct),
        LocalKnowledgeTools.EventsName => await ModelVocabulary.FillAsync(tool, db, ct),
        LocalKnowledgeTools.ClimateName => await ModelVocabulary.FillAsync(tool, db, ct),
        _ => throw new InvalidOperationException($"Unknown tool '{tool.Name}': add it to the tool-list switch."),
    };

    private static void AddDatabase(WebApplicationBuilder builder)
    {
        var dbPath = builder.Configuration["Platform:DbPath"] ?? "platform.db";
        builder.Services.AddDbContext<PlatformDb>(o => o.UseSqlite($"Data Source={dbPath}"));
    }

    private static void AddTokenValidation(IServiceCollection services, AuthOptions auth)
    {
        services.AddSingleton<IssuerKeys>();
        services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer();

        // Configured via DI (not inline) so the key resolver can use the app's single IssuerKeys instance.
        services.AddOptions<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme).Configure<IssuerKeys>((o, keys) =>
        {
            o.MapInboundClaims = false;                     // keep claim names as written in the token ("sub", not a long URI)
            o.RequireHttpsMetadata = false;
            o.TokenValidationParameters = new TokenValidationParameters
            {
                ValidateIssuer = true,  ValidIssuers = auth.Issuers.Select(i => i.Issuer).ToList(),
                ValidateAudience = true, ValidAudience = auth.Audience,
                ValidateLifetime = true, RequireExpirationTime = true, ClockSkew = TimeSpan.FromSeconds(30),
                ValidateIssuerSigningKey = true, RequireSignedTokens = true,
                ValidAlgorithms = [SecurityAlgorithms.RsaSha256],
                IssuerSigningKeyResolver = (_, token, kid, _) => keys.For(token.Issuer, kid),
            };
        });
        services.AddAuthorization(o => o.AddPolicy(ReadPolicy, p => p
            .RequireAuthenticatedUser()
            // "scope" may arrive as one space-separated string or as several claims, depending on the issuer: accept both.
            .RequireAssertion(ctx => ctx.User.FindAll("scope").SelectMany(c => c.Value.Split(' ')).Contains(auth.RequiredScope))));
    }
}
