using PowerMeter.Core.State;
using PowerMeter.Hardware.I2c;

namespace PowerMeter.Host.Services;

/// <summary>
/// Опрос плат АЦП (MCP3424) и публикация температур в общий кэш.
/// Период берётся из общего периода опроса плат, но не чаще, чем позволяет
/// время конверсии выбранной разрядности (18 бит — около 1.1 с на четыре канала).
/// </summary>
public sealed class AdcPollingService : BackgroundService
{
    private readonly AdcService _adc;
    private readonly MeterState _state;
    private readonly MeterConfiguration _configuration;
    private readonly ILogger<AdcPollingService> _logger;

    public AdcPollingService(
        AdcService adc,
        MeterState state,
        MeterConfiguration configuration,
        ILogger<AdcPollingService> logger)
    {
        _adc = adc;
        _state = state;
        _configuration = configuration;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await Task.Yield();

        while (!stoppingToken.IsCancellationRequested)
        {
            var settings = _configuration.Settings;
            var interval = Math.Max(settings.BoardPollIntervalMs, _adc.MinimumPollIntervalMs);

            try
            {
                var snapshots = _adc.Poll();
                _state.SetAdcBoards(snapshots);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception exception)
            {
                _logger.LogError(exception, "Ошибка опроса плат АЦП");
            }

            try
            {
                await Task.Delay(Math.Max(100, interval), stoppingToken);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }
}
