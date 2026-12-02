using PowerMeter.Core.Abstractions;
using PowerMeter.Core.Models;
using PowerMeter.Core.State;
using PowerMeter.Hardware.I2c;
using PowerMeter.Host.Services;

namespace PowerMeter.Host.Api;

public sealed record RelayUpdateRequest(bool State);

public static class RelayEndpoints
{
    public static IEndpointRouteBuilder MapRelayEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/relays", (MeterState state, BoardService boards, MeterConfiguration configuration) =>
        {
            var lines = new List<object>();

            // Подписи — из конфигурации: снимок опроса может отставать на период опроса.
            var configsByAddress = configuration.Chips
                .GroupBy(chip => chip.Address)
                .ToDictionary(group => group.Key, group => group.Last());

            foreach (var chip in state.Chips)
            {
                if (boards.GetChipIndex(chip.Address) is not int chipIndex)
                    continue;

                var config = configsByAddress.TryGetValue(chip.Address, out var found) ? found : null;

                for (var pin = 0; pin < BoardService.LinesPerChip; pin++)
                {
                    // Режим и маску берём из конфигурации: у offline-чипа снимок
                    // не обновляется, и линии выглядели бы доступными для записи.
                    var mode = config?.Mode ?? chip.Mode;
                    var directionMask = config?.DirectionMask ?? chip.DirectionMask;
                    var isOutputLine = mode == GpioChipMode.Output &&
                        (directionMask & (1 << pin)) != 0;
                    lines.Add(new
                    {
                        coilIndex = BoardService.ToCoilIndex(chipIndex, pin),
                        address = chip.Address,
                        board = chip.BoardId,
                        pin,
                        label = config?.GetLabel(pin) ?? chip.GetLabel(pin),
                        output = isOutputLine,
                        input = (chip.Inputs & (1 << pin)) != 0,
                        state = (chip.Outputs & (1 << pin)) != 0,
                        online = chip.Online
                    });
                }
            }

            return Results.Ok(lines);
        });

        app.MapPut("/api/relays/{coilIndex:int}", async (
            int coilIndex,
            RelayUpdateRequest request,
            BoardService boards,
            IConfigRepository repository,
            CancellationToken cancellationToken) =>
        {
            var result = await ApplyAsync(coilIndex, request.State, boards, repository, cancellationToken);
            return result;
        });

        app.MapPost("/api/relays/{coilIndex:int}/toggle", async (
            int coilIndex,
            BoardService boards,
            IConfigRepository repository,
            CancellationToken cancellationToken) =>
        {
            if (!BoardService.TryMapCoil(coilIndex, out var chipIndex, out var pin))
                return Results.BadRequest(new { error = "Индекс линии вне диапазона" });

            var address = boards.GetAddress(chipIndex);
            if (address is not int chipAddress)
                return Results.NotFound(new { error = "Чип не найден" });

            var snapshot = boards.GetSnapshot(chipAddress);
            var current = snapshot is not null && (snapshot.Outputs & (1 << pin)) != 0;
            return await ApplyAsync(coilIndex, !current, boards, repository, cancellationToken);
        });

        return app;
    }

    private static async Task<IResult> ApplyAsync(
        int coilIndex,
        bool state,
        BoardService boards,
        IConfigRepository repository,
        CancellationToken cancellationToken)
    {
        if (!BoardService.TryMapCoil(coilIndex, out var chipIndex, out var pin))
            return Results.BadRequest(new { error = "Индекс линии вне диапазона" });

        var address = boards.GetAddress(chipIndex);
        if (address is not int chipAddress)
            return Results.NotFound(new { error = "Чип не найден в конфигурации" });

        // Режим и маску проверяем по конфигурации, а не по снимку: у offline-чипа
        // снимок содержит устаревшие значения, и причина отказа была бы неверной.
        var configs = await repository.GetChipsAsync(cancellationToken);
        var config = configs.FirstOrDefault(item => item.Address == chipAddress);
        if (config is null)
            return Results.NotFound(new { error = $"Чип 0x{chipAddress:X2} не найден в конфигурации" });

        if (config.Mode == GpioChipMode.Input)
            return Results.Conflict(new
            {
                error = "Плата настроена как «только чтение». Переключите её в режим управления в настройках."
            });

        if ((config.DirectionMask & (1 << pin)) == 0)
            return Results.Conflict(new
            {
                error = "Линия настроена как вход. Разрешите её в маске направления чипа."
            });

        if (!boards.SetCoil(chipIndex, pin, state))
            return Results.Problem("Не удалось записать состояние линии");

        var outputs = boards.GetOutputState(chipIndex);
        await repository.SaveChipOutputAsync(chipAddress, outputs, cancellationToken);

        return Results.Ok(new
        {
            coilIndex,
            address = chipAddress,
            pin,
            state,
            outputs
        });
    }
}
