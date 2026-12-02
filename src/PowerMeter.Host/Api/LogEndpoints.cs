using PowerMeter.Core.Diagnostics;

namespace PowerMeter.Host.Api;

public static class LogEndpoints
{
    public static IEndpointRouteBuilder MapLogEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/logs", (ErrorLogStore store, int? limit) =>
        {
            var entries = store.Snapshot(limit ?? 200);
            return Results.Ok(new
            {
                entries,
                count = store.Count,
                capacity = store.Capacity,
                totalWritten = store.TotalWritten,
                dropped = store.Dropped
            });
        });

        app.MapDelete("/api/logs", (ErrorLogStore store) =>
        {
            store.Clear();
            return Results.Ok(new { cleared = true });
        });

        return app;
    }
}
