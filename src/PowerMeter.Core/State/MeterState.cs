using System.Collections.Concurrent;
using PowerMeter.Core.Models;

namespace PowerMeter.Core.State;

/// <summary>
/// Общий потокобезопасный кэш состояния: последние измерения, снимки плат и статус источника.
/// Читается Modbus-сервером и REST API, пишется фоновыми сервисами.
/// </summary>
public sealed class MeterState
{
    private readonly ConcurrentDictionary<int, MeasurementSample> _latest = new();
    private IReadOnlyList<ChipSnapshot> _chips = Array.Empty<ChipSnapshot>();
    private MeasurementSourceHealth _source = MeasurementSourceHealth.Stopped("none");
    private long _samplesWritten;
    private long _readErrors;
    private long _configVersion;

    public DateTimeOffset StartedAt { get; } = DateTimeOffset.UtcNow;

    public long SamplesWritten => Interlocked.Read(ref _samplesWritten);
    public long ReadErrors => Interlocked.Read(ref _readErrors);
    public long ConfigVersion => Interlocked.Read(ref _configVersion);

    public MeasurementSourceHealth SourceHealth => Volatile.Read(ref _source);

    public IReadOnlyList<ChipSnapshot> Chips => Volatile.Read(ref _chips);

    public void UpdateSample(MeasurementSample sample) => _latest[sample.ChannelId] = sample;

    public void RemoveChannel(int channelId) => _latest.TryRemove(channelId, out _);

    public void ClearChannels() => _latest.Clear();

    public IReadOnlyList<MeasurementSample> GetLatest() =>
        _latest.Values.OrderBy(s => s.ChannelId).ToArray();

    public MeasurementSample? GetLatest(int channelId) =>
        _latest.TryGetValue(channelId, out var sample) ? sample : null;

    public void SetChips(IReadOnlyList<ChipSnapshot> chips) => Volatile.Write(ref _chips, chips);

    public void SetSourceHealth(MeasurementSourceHealth health) => Volatile.Write(ref _source, health);

    public void IncrementSamplesWritten(long count = 1) => Interlocked.Add(ref _samplesWritten, count);

    public void IncrementReadErrors() => Interlocked.Increment(ref _readErrors);

    /// <summary>Сигнал фоновым сервисам перечитать конфигурацию.</summary>
    public long BumpConfigVersion() => Interlocked.Increment(ref _configVersion);

    public IReadOnlyList<BoardSnapshot> GetBoards()
    {
        return Chips
            .GroupBy(c => c.BoardId)
            .OrderBy(g => g.Key)
            .Select(g => new BoardSnapshot(g.Key, g.OrderBy(c => c.Slot).ToArray()))
            .ToArray();
    }

    public int OnlineChips => Chips.Count(c => c.Online);
}
