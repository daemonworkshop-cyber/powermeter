using PowerMeter.Core.Abstractions;
using PowerMeter.Core.State;
using PowerMeter.Host.Services;

namespace PowerMeter.Host.Api;

public static class MeasurementEndpoints
{
    private static readonly TimeSpan MaxRange = TimeSpan.FromDays(31);

    public static IEndpointRouteBuilder MapMeasurementEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/measurements/latest", (MeterState state) =>
            Results.Ok(state.GetLatest()));

        app.MapGet("/api/measurements", async (
            int? channelId,
            long? from,
            long? to,
            IMeasurementRepository repository,
            MeterState state,
            CancellationToken cancellationToken) =>
        {
            if (channelId is null)
                return Results.Ok(state.GetLatest());

            var toDate = to is long toMilliseconds
                ? DateTimeOffset.FromUnixTimeMilliseconds(toMilliseconds)
                : DateTimeOffset.UtcNow;

            var fromDate = from is long fromMilliseconds
                ? DateTimeOffset.FromUnixTimeMilliseconds(fromMilliseconds)
                : toDate.AddHours(-24);

            if (fromDate > toDate)
                return Results.BadRequest(new { error = "Начало диапазона позже конца" });

            if (toDate - fromDate > MaxRange)
                return Results.BadRequest(new { error = "Диапазон больше 31 дня" });

            var samples = await repository.GetRangeAsync(channelId.Value, fromDate, toDate, cancellationToken);
            return Results.Ok(samples);
        });

        app.MapGet("/api/measurements/count", async (
            IMeasurementRepository repository,
            CancellationToken cancellationToken) =>
            Results.Ok(new { count = await repository.CountAsync(cancellationToken) }));

        return app;
    }
}
