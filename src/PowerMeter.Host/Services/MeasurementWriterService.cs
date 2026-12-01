using PowerMeter.Core.Abstractions;
using PowerMeter.Core.Models;
using PowerMeter.Core.State;

namespace PowerMeter.Host.Services;

/// <summary>
/// Единственный писатель измерений в SQLite. Копит записи и сохраняет их пакетом,
/// чтобы не открывать транзакцию на каждое измерение.
/// </summary>
public sealed class MeasurementWriterService : BackgroundService
{
    private const int BatchSize = 128;
    private static readonly TimeSpan FlushInterval = TimeSpan.FromMilliseconds(500);

    private readonly MeasurementQueue _queue;
    private readonly IMeasurementRepository _repository;
    private readonly MeterState _state;
    private readonly ILogger<MeasurementWriterService> _logger;

    public MeasurementWriterService(
        MeasurementQueue queue,
        IMeasurementRepository repository,
        MeterState state,
        ILogger<MeasurementWriterService> logger)
    {
        _queue = queue;
        _repository = repository;
        _state = state;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await Task.Yield();

        var buffer = new List<MeasurementSample>(BatchSize);
        var lastFlush = DateTimeOffset.UtcNow;

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                while (buffer.Count < BatchSize && _queue.TryRead(out var sample) && sample is not null)
                    buffer.Add(sample);

                var flushDue = buffer.Count >= BatchSize ||
                               (buffer.Count > 0 && DateTimeOffset.UtcNow - lastFlush >= FlushInterval);

                if (flushDue)
                {
                    await FlushAsync(buffer, stoppingToken);
                    lastFlush = DateTimeOffset.UtcNow;
                }
                else if (buffer.Count == 0)
                {
                    await _queue.WaitToReadAsync(stoppingToken);
                }
                else
                {
                    await Task.Delay(100, stoppingToken);
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception exception)
            {
                _logger.LogError(exception, "Ошибка записи измерений в SQLite");
                await Task.Delay(1000, stoppingToken);
            }
        }

        if (buffer.Count > 0)
        {
            try
            {
                await FlushAsync(buffer, CancellationToken.None);
                _logger.LogInformation("Сохранено {Count} измерений при остановке", buffer.Count);
            }
            catch (Exception exception)
            {
                _logger.LogError(exception, "Не удалось сохранить остаток измерений при остановке");
            }
        }
    }

    private async Task FlushAsync(List<MeasurementSample> buffer, CancellationToken cancellationToken)
    {
        if (buffer.Count == 0)
            return;

        await _repository.InsertAsync(buffer, cancellationToken);
        _state.IncrementSamplesWritten(buffer.Count);
        buffer.Clear();
    }
}
