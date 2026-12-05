using Microsoft.Extensions.Options;
using Platform.Auth;
using Platform.Startup;

namespace Platform.Tracing;

public static class TraceEndpoint
{
    /// <summary>POST /trace/take: the caller's own recent traces, removed as they are handed out. Same token and scope as the tool.</summary>
    public static void MapTrace(this WebApplication app)
    {
        if (!app.Services.GetRequiredService<IOptions<TraceOptions>>().Value.Enabled) return;
        app.MapPost("/trace/take", (CallerAccessor caller, TraceStore traces) => Results.Ok(traces.Take(caller.Current())))
            .RequireAuthorization(ServiceRegistration.ReadPolicy);
    }
}
