using PowerMeter.Core.Models;

namespace PowerMeter.Core.Abstractions;

public interface IMeasurementRepository
{
    Task InitializeAsync(CancellationToken cancellationToken = default);

    /// <summary>Пакетная запись измерений в одной транзакции.</summary>
    Task InsertAsync(IReadOnlyList<MeasurementSample> samples, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<MeasurementSample>> GetLatestAsync(int limit, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<MeasurementSample>> GetRangeAsync(
        int channelId,
        DateTimeOffset from,
        DateTimeOffset to,
        CancellationToken cancellationToken = default);

    Task<long> CountAsync(CancellationToken cancellationToken = default);
}

/// <summary>
/// Публикация измерений во внешние системы (MQTT). В первой вехе — заглушка.
/// </summary>
public interface IPublisher
{
    Task PublishAsync(MeasurementSample sample, CancellationToken cancellationToken = default);
}

public sealed class NullPublisher : IPublisher
{
    public Task PublishAsync(MeasurementSample sample, CancellationToken cancellationToken = default) =>
        Task.CompletedTask;
}
