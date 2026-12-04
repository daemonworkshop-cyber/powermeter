using PowerMeter.Core.Abstractions;
using PowerMeter.Core.Models;
using PowerMeter.Core.State;

namespace PowerMeter.Host.Services;

/// <summary>
/// Круговой опрос включённых каналов: одно измерение за итерацию,
/// результат в кэш состояния и очередь записи.
/// </summary>
public sealed class MeasurementScheduler : BackgroundService
{
    private static readonly TimeSpan RestartDelay = TimeSpan.FromSeconds(30);

    private readonly MeasurementSourceProvider _sources;
    private readonly MeterConfiguration _configuration;
    private readonly MeterState _state;
    private readonly MeasurementQueue _queue;
    private readonly IPublisher _publisher;
    private readonly ILogger<MeasurementScheduler> _logger;

    private IMeasurementSource? _active;
    private MeasurementSourceKind? _activeKind;
    private double _activeSampleTime = double.NaN;
    private string? _activeDriver;
    private I2cLayout? _activeLayout;
    private int _cursor;
    private long _observedVersion = -1;

    public MeasurementScheduler(
        MeasurementSourceProvider sources,
        MeterConfiguration configuration,
        MeterState state,
        MeasurementQueue queue,
        IPublisher publisher,
        ILogger<MeasurementScheduler> logger)
    {
        _sources = sources;
        _configuration = configuration;
        _state = state;
        _queue = queue;
        _publisher = publisher;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await Task.Yield();

        while (!stoppingToken.IsCancellationRequested)
        {
            var settings = _configuration.Settings;

            try
            {
                if (_observedVersion != _configuration.Version)
                {
                    _cursor = 0;
                    _observedVersion = _configuration.Version;
                }

                var channels = _configuration.Channels.Where(channel => channel.Enabled).ToArray();
                if (channels.Length == 0)
                {
                    _state.ClearProbe();
                    await Task.Delay(1000, stoppingToken);
                    continue;
                }

                await EnsureSourceAsync(settings, stoppingToken);

                var source = _active;
                if (source is null || source.Health.State != MeasurementSourceState.Ready)
                {
                    await WaitForRetryAsync(stoppingToken);
                    continue;
                }

                var channel = channels[_cursor % channels.Length];
                _cursor++;

                _state.BeginProbe(channel);
                var sample = await source.ReadAsync(channel, stoppingToken);
                _state.CompleteProbe(sample is not null);
                _state.SetSourceHealth(source.Health);

                if (sample is null)
                {
                    _state.IncrementReadErrors();
                }
                else
                {
                    _state.UpdateSample(sample);
                    _queue.Enqueue(sample);
                    await _publisher.PublishAsync(sample, stoppingToken);
                }

                if (settings.MeasurementIntervalMs > 0)
                    await Task.Delay(settings.MeasurementIntervalMs, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception exception)
            {
                _logger.LogError(exception, "Ошибка цикла измерений");
                await Task.Delay(2000, stoppingToken);
            }
        }
    }

    private async Task EnsureSourceAsync(MeterSettings settings, CancellationToken cancellationToken)
    {
        var kind = settings.Source;
        var needsRestart = _active is null ||
                           _activeKind != kind ||
                           Math.Abs(_activeSampleTime - settings.SampleTime) > 0.0001 ||
                           !string.Equals(_activeDriver, settings.Driver, StringComparison.Ordinal) ||
                           _activeLayout != settings.Layout ||
                           _active.Health.State is MeasurementSourceState.Failed or MeasurementSourceState.Stopped;

        if (!needsRestart)
            return;

        if (_active is not null && _activeKind != kind)
            await _active.StopAsync(cancellationToken);

        if (_active is null || _activeKind != kind)
        {
            _active = _sources.Resolve(kind);
            _activeKind = kind;
        }

        SetHealth(_active, MeasurementSourceState.Starting, "Запуск");
        await _active.StartAsync(_configuration.Channels, settings, cancellationToken);
        _activeSampleTime = settings.SampleTime;
        _activeDriver = settings.Driver;
        _activeLayout = settings.Layout;
        _state.SetSourceHealth(_active.Health);

        if (_active.Health.State != MeasurementSourceState.Ready)
            _logger.LogWarning("Источник измерений не готов: {State} ({Message})",
                _active.Health.State, _active.Health.Message);
    }

    private async Task WaitForRetryAsync(CancellationToken cancellationToken)
    {
        var version = _configuration.Version;
        var deadline = DateTimeOffset.UtcNow + RestartDelay;

        while (DateTimeOffset.UtcNow < deadline)
        {
            if (_configuration.Version != version)
                return;

            await Task.Delay(500, cancellationToken);
        }
    }

    private void SetHealth(IMeasurementSource source, MeasurementSourceState state, string? message)
    {
        // Источник публикует своё состояние сам; здесь важен промежуточный статус для UI.
        _state.SetSourceHealth(new MeasurementSourceHealth(source.Name, state, message, DateTimeOffset.UtcNow));
    }

    public override async Task StopAsync(CancellationToken cancellationToken)
    {
        if (_active is not null)
        {
            try
            {
                await _active.StopAsync(cancellationToken);
            }
            catch (Exception exception)
            {
                _logger.LogWarning(exception, "Ошибка остановки источника измерений");
            }
        }

        await base.StopAsync(cancellationToken);
    }
}
