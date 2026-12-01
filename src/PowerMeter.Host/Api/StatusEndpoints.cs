using PowerMeter.Core.Abstractions;
using PowerMeter.Core.State;
using PowerMeter.Hardware.I2c;
using PowerMeter.Host.Services;
using PowerMeter.Storage;

namespace PowerMeter.Host.Api;

public sealed record ChipUpdateRequest(
    bool? Enabled,
    ushort? DirectionMask,
    ushort? InvertMask,
    ushort? OutputState);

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
                uptimeSeconds = (long)(DateTimeOffset.UtcNow - state.StartedAt).TotalSeconds,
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
                channels = configuration.Channels.Count(static channel => channel.Enabled),
                database = repository.DatabasePath
            });
        });

        app.MapGet("/api/boards", (MeterState state, MeterConfiguration configuration) =>
        {
            var settings = configuration.Settings;
            return Results.Ok(new
            {
                chips = state.Chips,
                boards = state.GetBoards(),
                i2cEnabled = settings.I2cEnabled,
                firstBoardAddress = settings.FirstBoardAddress,
                chipCount = settings.ChipCount,
                pollIntervalMs = settings.BoardPollIntervalMs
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

        if (request.DirectionMask is ushort direction)
            chip.DirectionMask = direction;

        if (request.InvertMask is ushort invert)
            chip.InvertMask = invert;

        if (request.OutputState is ushort output)
            chip.OutputState = output;

        await configuration.SaveChipAsync(chip, cancellationToken);
        return Results.Ok(chip);
    }
}
