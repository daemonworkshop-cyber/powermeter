using PowerMeter.Core.Models;
using PowerMeter.Core.State;
using PowerMeter.Hardware.I2c;
using PowerMeter.Host.Services;

namespace PowerMeter.Host.Api;

public sealed record AdcUpdateRequest(
    bool? Enabled,
    AdcSensorKind? Sensor,
    AdcDividerKind? Divider,
    double? ReferenceOhm,
    double? Beta,
    double? SeriesOhm,
    double? BridgeResistor1Ohm,
    double? BridgeResistor2Ohm,
    double? BridgeResistor3Ohm,
    double? SupplyVoltage,
    double? ReferenceVoltage,
    int? Gain,
    int? Resolution,
    string[]? ChannelLabels);

public static class AdcEndpoints
{
    public static IEndpointRouteBuilder MapAdcEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/adc", (MeterState state, MeterConfiguration configuration, AdcService adc) =>
        {
            var settings = configuration.Settings;

            // Снимки опроса и конфигурация сопоставляются по адресу: пока плата
            // не опрашивалась (или опрос выключен), показываем конфиг и пустые каналы.
            var snapshots = state.AdcBoards
                .GroupBy(board => board.Address)
                .ToDictionary(group => group.Key, group => group.Last());

            var configs = configuration.AdcBoards
                .GroupBy(board => board.Address)
                .ToDictionary(group => group.Key, group => group.Last());

            var addresses = configs.Keys
                .Concat(snapshots.Keys)
                .Distinct()
                .OrderBy(address => address)
                .ToArray();

            var boards = addresses.Select(address =>
            {
                var config = configs.TryGetValue(address, out var saved)
                    ? saved
                    : new AdcBoardConfig { Address = address };

                var snapshot = snapshots.TryGetValue(address, out var live)
                    ? live
                    : new AdcBoardSnapshot(
                        address,
                        Online: false,
                        DataValid: false,
                        config.Enabled,
                        config.Sensor,
                        Array.Empty<AdcChannelSnapshot>(),
                        settings.I2cEnabled ? "Нет данных опроса" : "I2C отключён в настройках",
                        DateTimeOffset.UtcNow);

                return new
                {
                    address,
                    online = snapshot.Online,
                    dataValid = snapshot.DataValid,
                    enabled = config.Enabled,
                    sensor = config.Sensor,
                    lastError = snapshot.LastError,
                    updatedAt = snapshot.UpdatedAt,
                    config,
                    channels = snapshot.Channels
                };
            }).ToArray();

            return Results.Ok(new
            {
                enabled = settings.AdcEnabled,
                i2cEnabled = settings.I2cEnabled,
                firstAddress = settings.AdcFirstAddress,
                count = settings.AdcCount,
                pollIntervalMs = settings.BoardPollIntervalMs,
                minimumPollIntervalMs = adc.MinimumPollIntervalMs,
                boards
            });
        });

        // Сканирование шины: список плат приводится к реально отвечающим,
        // затем каждая опрашивается. Так подключённая на горячую плата
        // появляется в интерфейсе без перезапуска службы.
        app.MapPost("/api/adc/scan", async (
            MeterConfiguration configuration,
            AdcService adc,
            MeterState state,
            CancellationToken cancellationToken) =>
        {
            var found = await configuration.SyncAdcBoardsAsync(cancellationToken);
            var snapshots = adc.Rescan();
            state.SetAdcBoards(snapshots);
            return Results.Ok(new { found, boards = snapshots });
        });

        app.MapPost("/api/adc/rescan", (AdcService adc, MeterState state) =>
        {
            var snapshots = adc.Rescan();
            state.SetAdcBoards(snapshots);
            return Results.Ok(new { boards = snapshots });
        });

        app.MapPut("/api/adc/{address:int}", async (
            int address,
            AdcUpdateRequest request,
            MeterConfiguration configuration,
            CancellationToken cancellationToken) =>
        {
            // Плата должна быть найдена сканированием: конфигурация не создаёт
            // записи для неотвечающих адресов, иначе они вернулись бы фантомами.
            var board = configuration.AdcBoards.FirstOrDefault(item => item.Address == address);
            if (board is null)
                return Results.NotFound(new
                {
                    error = $"Плата АЦП 0x{address:X2} не найдена. Нажмите «Сканировать I2C» на странице плат."
                });

            var copy = board.Clone();

            if (request.Enabled is bool enabled)
                copy.Enabled = enabled;

            if (request.Sensor is AdcSensorKind sensor)
                copy.Sensor = sensor;

            if (request.Divider is AdcDividerKind divider)
                copy.Divider = divider;

            if (request.ReferenceOhm is double r0)
                copy.ReferenceOhm = r0;

            if (request.Beta is double beta)
                copy.Beta = beta;

            if (request.SeriesOhm is double series)
                copy.SeriesOhm = series;

            if (request.BridgeResistor1Ohm is double bridge1)
                copy.BridgeResistor1Ohm = bridge1;

            if (request.BridgeResistor2Ohm is double bridge2)
                copy.BridgeResistor2Ohm = bridge2;

            if (request.BridgeResistor3Ohm is double bridge3)
                copy.BridgeResistor3Ohm = bridge3;

            if (request.SupplyVoltage is double supply)
                copy.SupplyVoltage = supply;

            if (request.ReferenceVoltage is double vref)
                copy.ReferenceVoltage = vref;

            if (request.Gain is int gain)
                copy.Gain = gain;

            if (request.Resolution is int resolution)
                copy.Resolution = resolution;

            if (request.ChannelLabels is { } labels)
                copy.ChannelLabels = labels.ToList();

            copy.Normalize();

            var saved = await configuration.SaveAdcBoardAsync(copy, cancellationToken);
            return Results.Ok(saved);
        });

        return app;
    }
}
