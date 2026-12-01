using PowerMeter.Core.Models;
using PowerMeter.Host.Services;

namespace PowerMeter.Host.Api;

public static class ChannelEndpoints
{
    public static IEndpointRouteBuilder MapChannelEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/channels", (MeterConfiguration configuration) =>
            Results.Ok(configuration.Channels));

        app.MapPost("/api/channels", async (
            ChannelConfig channel,
            MeterConfiguration configuration,
            CancellationToken cancellationToken) =>
        {
            var saved = await configuration.SaveChannelAsync(channel, cancellationToken);
            return Results.Ok(saved);
        });

        app.MapDelete("/api/channels/{id:int}", async (
            int id,
            MeterConfiguration configuration,
            CancellationToken cancellationToken) =>
        {
            if (configuration.Channels.All(channel => channel.Id != id))
                return Results.NotFound(new { error = "Канал не найден" });

            await configuration.DeleteChannelAsync(id, cancellationToken);
            return Results.NoContent();
        });

        return app;
    }
}
