using PowerMeter.Core.Abstractions;
using PowerMeter.Core.Models;
using PowerMeter.Core.State;
using PowerMeter.Hardware.I2c;
using PowerMeter.Host.Services;
using PowerMeter.Storage;

namespace PowerMeter.Host.Api;

public sealed record ChipUpdateRequest(
    bool? Enabled,
    GpioChipMode? Mode,
    ushort? DirectionMask,
    ushort? InvertMask,
    ushort? OutputInvertMask,
    ushort? OutputState,
    string[]? LineLabels);

public static class StatusEndpoints
{
    public static IEndpointRouteBuilder MapStatusEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/health", (
            MeterState state,
            MeterConfiguration configuration,
            SqliteConfigRepository repository) =>
        {
            var settings = configuration.Settings;
            return Results.Ok(new
            {
                status = state.SourceHealth.State == Core.Models.MeasurementSourceState.Failed ? "degraded" : "ok",
                deviceName = settings.DeviceName,
                uptimeSeconds = (long)state.Uptime.TotalSeconds,
                source = new
                {
                    name = state.SourceHealth.Name,
                    state = state.SourceHealth.State.ToString(),
                    message = state.SourceHealth.Message,
                    updatedAt = state.SourceHealth.UpdatedAt
                },
                samplesWritten = state.SamplesWritten,
                readErrors = state.ReadErrors,
                chipsOnline = state.OnlineChips,
                chipsTotal = settings.ChipCount,
                adcOnline = state.OnlineAdcBoards,
                adcValid = state.ValidAdcBoards,
                adcTotal = configuration.AdcBoards.Count(board => board.Enabled),
                channels = configuration.Channels.Count(static channel => channel.Enabled),
                database = repository.DatabasePath,
                activeChannel = state.GetProbe()
            });
        });

        // Маячок текущего опроса: отдельный endpoint, чтобы страница могла обновлять
        // его чаще общего health (чтение канала занимает секунды, и «застывший»
        // индикатор не отличить от зависшего опроса).
        app.MapGet("/api/probe", (MeterState state) => Results.Ok(state.GetProbe()));

        app.MapGet("/api/boards", (MeterState state, MeterConfiguration configuration) =>
        {
            var settings = configuration.Settings;

            // Настройки линий берём из конфигурации, а не из снимка опроса: снимок
            // обновляется раз в период опроса (а при offline-чипе не обновляется вовсе),
            // поэтому правку режима и подписей пользователь иначе ждал бы напрасно.
            var configsByAddress = configuration.Chips
                .GroupBy(chip => chip.Address)
                .ToDictionary(group => group.Key, group => group.Last());

            var chips = state.Chips
                .Select(chip => configsByAddress.TryGetValue(chip.Address, out var config)
                    ? chip with
                    {
                        Enabled = config.Enabled,
                        Mode = config.Mode,
                        DirectionMask = config.DirectionMask,
                        InvertMask = config.InvertMask,
                        OutputInvertMask = config.OutputInvertMask,
                        LineLabels = config.LineLabels
                    }
                    : chip)
                .ToArray();

            return Results.Ok(new
            {
                chips,
                boards = state.GetBoards(),
                i2cEnabled = settings.I2cEnabled,
                firstBoardAddress = settings.FirstBoardAddress,
                chipCount = settings.ChipCount,
                pollIntervalMs = settings.BoardPollIntervalMs,
                debounceSamples = settings.InputDebounceSamples,
                debounceMs = settings.InputDebounceMs
            });
        });

        app.MapPost("/api/boards/rescan", (BoardService boards, MeterState state) =>
        {
            var snapshots = boards.Rescan();
            state.SetChips(snapshots);
            return Results.Ok(new { chips = snapshots });
        });

        app.MapPut("/api/boards/{address:int}", UpdateChipAsync);

        return app;
    }

    private static async Task<IResult> UpdateChipAsync(
        int address,
        ChipUpdateRequest request,
        IConfigRepository repository,
        MeterConfiguration configuration,
        CancellationToken cancellationToken)
    {
        var chips = await repository.GetChipsAsync(cancellationToken);
        var chip = chips.FirstOrDefault(item => item.Address == address);
        if (chip is null)
            return Results.NotFound(new { error = $"Чип 0x{address:X2} не найден в конфигурации" });

        if (request.Enabled is bool enabled)
            chip.Enabled = enabled;

        if (request.Mode is GpioChipMode mode)
            chip.Mode = mode;

        if (request.DirectionMask is ushort direction)
            chip.DirectionMask = direction;

        if (request.InvertMask is ushort invert)
            chip.InvertMask = invert;

        if (request.OutputInvertMask is ushort outputInvert)
            chip.OutputInvertMask = outputInvert;

        if (request.OutputState is ushort output)
            chip.OutputState = output;

        if (request.LineLabels is { } labels)
            chip.LineLabels = labels.ToList();

        chip.NormalizeLabels();

        await configuration.SaveChipAsync(chip, cancellationToken);
        return Results.Ok(chip);
    }
}
