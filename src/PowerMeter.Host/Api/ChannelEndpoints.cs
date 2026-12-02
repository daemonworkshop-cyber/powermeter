using PowerMeter.Core.Models;
using PowerMeter.Host.Services;

namespace PowerMeter.Host.Api;

public static class ChannelEndpoints
{
    // CS5463 управляет каналом напряжения двумя линиями (voltage0/voltage1),
    // поэтому SetCircuit в драйвере принимает только 0..3. На значениях 4 и 5
    // он молча выходит, не переключив ни плату, ни канал тока.
    private const int Cs5463MaxVoltageChannel = 3;

    private static string? ValidateVoltageChannels(ChannelConfig[] channels, MeterSettings settings)
    {
        if (!string.Equals(settings.Driver, "cs5463", StringComparison.OrdinalIgnoreCase))
            return null;

        var invalid = channels
            .Where(channel => channel.VoltageChannel > Cs5463MaxVoltageChannel)
            .Select(channel => string.IsNullOrWhiteSpace(channel.Name)
                ? "#" + channel.Id
                : channel.Name + " (V" + channel.VoltageChannel + ")")
            .ToArray();

        if (invalid.Length == 0)
            return null;

        return "Драйвер CS5463 поддерживает канал напряжения только 0..3 " +
               "(V1-N, V2-N, V3-N, V1-V2). Исправьте: " + string.Join(", ", invalid);
    }

    public static IEndpointRouteBuilder MapChannelEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/channels", (MeterConfiguration configuration) =>
            Results.Ok(configuration.Channels));

        app.MapPost("/api/channels", async (
            ChannelConfig channel,
            MeterConfiguration configuration,
            CancellationToken cancellationToken) =>
        {
            var voltageError = ValidateVoltageChannels(new[] { channel }, configuration.Settings);
            if (voltageError is not null)
                return Results.BadRequest(new { error = voltageError });

            var saved = await configuration.SaveChannelAsync(channel, cancellationToken);
            return Results.Ok(saved);
        });

        // Пакетное сохранение: используется формой «добавить каналов пачкой» и кнопкой «Сохранить все».
        app.MapPut("/api/channels", async (
            ChannelConfig[] channels,
            MeterConfiguration configuration,
            CancellationToken cancellationToken) =>
        {
            if (channels.Length == 0)
                return Results.Ok(Array.Empty<ChannelConfig>());

            var duplicateIds = channels
                .Where(channel => channel.Id > 0)
                .GroupBy(channel => channel.Id)
                .Where(group => group.Count() > 1)
                .Select(group => group.Key)
                .ToArray();

            if (duplicateIds.Length > 0)
            {
                return Results.BadRequest(new
                {
                    error = "В списке повторяются Id каналов: " + string.Join(", ", duplicateIds)
                });
            }

            var voltageError = ValidateVoltageChannels(channels, configuration.Settings);
            if (voltageError is not null)
                return Results.BadRequest(new { error = voltageError });

            var saved = await configuration.SaveChannelsAsync(channels, cancellationToken);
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
