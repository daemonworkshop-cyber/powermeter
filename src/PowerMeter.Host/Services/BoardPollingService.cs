using PowerMeter.Core.Abstractions;
using PowerMeter.Core.Models;
using PowerMeter.Core.State;
using PowerMeter.Hardware.I2c;

namespace PowerMeter.Host.Services;

/// <summary>
/// Опрос плат расширения и публикация состояния в кэш. Изменения входов
/// фиксируются в таблице Relays, чтобы после рестарта было видно последнее состояние.
/// </summary>
public sealed class BoardPollingService : BackgroundService
{
    private const int LinesPerChip = BoardService.LinesPerChip;

    private readonly BoardService _boards;
    private readonly MeterState _state;
    private readonly IConfigRepository _repository;
    private readonly MeterConfiguration _configuration;
    private readonly ILogger<BoardPollingService> _logger;
    private readonly Dictionary<(int Address, int Pin), bool> _inputs = new();

    private bool _primed;

    public BoardPollingService(
        BoardService boards,
        MeterState state,
        IConfigRepository repository,
        MeterConfiguration configuration,
        ILogger<BoardPollingService> logger)
    {
        _boards = boards;
        _state = state;
        _repository = repository;
        _configuration = configuration;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await Task.Yield();

        while (!stoppingToken.IsCancellationRequested)
        {
            var interval = _configuration.Settings.BoardPollIntervalMs;

            try
            {
                var snapshots = _boards.Poll();
                _state.SetChips(snapshots);
                await PersistInputChangesAsync(snapshots, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception exception)
            {
                _logger.LogError(exception, "Ошибка опроса плат расширения");
            }

            try
            {
                await Task.Delay(Math.Max(50, interval), stoppingToken);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }

    private async Task PersistInputChangesAsync(
        IReadOnlyList<ChipSnapshot> snapshots,
        CancellationToken cancellationToken)
    {
        var firstPass = !_primed;

        foreach (var chip in snapshots)
        {
            if (!chip.Online)
                continue;

            for (var pin = 0; pin < LinesPerChip; pin++)
            {
                var state = (chip.Inputs & (1 << pin)) != 0;
                var key = (chip.Address, pin);

                if (_inputs.TryGetValue(key, out var previous) && previous == state)
                    continue;

                _inputs[key] = state;

                if (firstPass)
                    continue;

                await _repository.SaveRelayStateAsync(
                    chip.Address, pin, state, chip.UpdatedAt, cancellationToken);
            }
        }

        _primed = true;
    }
}
