using PowerMeter.Core.Models;

namespace PowerMeter.Core.Abstractions;

/// <summary>
/// Источник измерений мощности: Node-мост над CS5463/CS5490 или отладочный генератор.
/// </summary>
public interface IMeasurementSource : IAsyncDisposable
{
    string Name { get; }

    MeasurementSourceHealth Health { get; }

    Task StartAsync(IReadOnlyList<ChannelConfig> channels, MeterSettings settings, CancellationToken cancellationToken);

    /// <summary>Выполняет одно измерение канала. null — измерение не удалось.</summary>
    Task<MeasurementSample?> ReadAsync(ChannelConfig channel, CancellationToken cancellationToken);

    Task StopAsync(CancellationToken cancellationToken);
}
