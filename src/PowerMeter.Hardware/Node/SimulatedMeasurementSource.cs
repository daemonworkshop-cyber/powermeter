using Microsoft.Extensions.Logging;
using PowerMeter.Core.Abstractions;
using PowerMeter.Core.Models;

namespace PowerMeter.Hardware.Node;

/// <summary>
/// Отладочный источник: выдаёт правдоподобные значения без железа.
/// Включается настройкой Source = Simulated, чтобы проверить веб и Modbus на ПК.
/// </summary>
public sealed class SimulatedMeasurementSource : IMeasurementSource
{
    private readonly ILogger<SimulatedMeasurementSource> _logger;
    private MeasurementSourceHealth _health = MeasurementSourceHealth.Stopped("simulated");
    private bool _started;

    public SimulatedMeasurementSource(ILogger<SimulatedMeasurementSource> logger)
    {
        _logger = logger;
    }

    public string Name => "simulated";

    public MeasurementSourceHealth Health => Volatile.Read(ref _health);

    public Task StartAsync(
        IReadOnlyList<ChannelConfig> channels,
        MeterSettings settings,
        CancellationToken cancellationToken)
    {
        _started = true;
        SetHealth(MeasurementSourceState.Ready, "Отладочный генератор");
        _logger.LogInformation("Источник измерений: симулятор");
        return Task.CompletedTask;
    }

    public async Task<MeasurementSample?> ReadAsync(ChannelConfig channel, CancellationToken cancellationToken)
    {
        if (!_started)
            return null;

        await Task.Delay(20, cancellationToken);

        var now = DateTimeOffset.UtcNow;
        var seconds = now.ToUnixTimeMilliseconds() / 1000.0;
        var offset = channel.Id * 0.7;

        var voltage = 230.0 + 4.0 * Math.Sin(seconds / 9.0 + offset);
        var current = Math.Max(0.0, 4.0 + 3.0 * Math.Sin(seconds / 13.0 + offset));
        var powerFactor = Math.Clamp(0.9 + 0.06 * Math.Sin(seconds / 21.0), -1, 1);

        var apparent = voltage * current;
        var active = apparent * powerFactor;
        var reactive = Math.Sqrt(Math.Max(0, apparent * apparent - active * active));
        var frequency = 50.0 + 0.03 * Math.Sin(seconds / 31.0);

        return new MeasurementSample(
            channel.Id, voltage, current, active, reactive, powerFactor, frequency, now);
    }

    public Task StopAsync(CancellationToken cancellationToken)
    {
        _started = false;
        SetHealth(MeasurementSourceState.Stopped, null);
        return Task.CompletedTask;
    }

    private void SetHealth(MeasurementSourceState state, string? message) =>
        Volatile.Write(ref _health, new MeasurementSourceHealth(Name, state, message, DateTimeOffset.UtcNow));

    public ValueTask DisposeAsync()
    {
        _started = false;
        return ValueTask.CompletedTask;
    }
}
