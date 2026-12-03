using System.Collections.Concurrent;
using System.Diagnostics;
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
    private IReadOnlyList<AdcBoardSnapshot> _adcBoards = Array.Empty<AdcBoardSnapshot>();
    private MeasurementSourceHealth _source = MeasurementSourceHealth.Stopped("none");
    private ActiveProbe? _probe;
    private long _probeStartTimestamp;
    private long _samplesWritten;
    private long _readErrors;
    private long _configVersion;

    private readonly long _startTimestamp = Stopwatch.GetTimestamp();

    /// <summary>
    /// Время работы сервиса по монотонным часам. Системное время на Raspberry Pi
    /// без RTC «прыгает» после синхронизации NTP, из-за чего аптайм по wall-clock
    /// обгонял реальное время.
    /// </summary>
    public TimeSpan Uptime => Stopwatch.GetElapsedTime(_startTimestamp);

    /// <summary>Момент старта, восстановленный от монотонного аптайма.</summary>
    public DateTimeOffset StartedAt => DateTimeOffset.UtcNow - Uptime;

    public long SamplesWritten => Interlocked.Read(ref _samplesWritten);
    public long ReadErrors => Interlocked.Read(ref _readErrors);
    public long ConfigVersion => Interlocked.Read(ref _configVersion);

    public MeasurementSourceHealth SourceHealth => Volatile.Read(ref _source);

    public IReadOnlyList<ChipSnapshot> Chips => Volatile.Read(ref _chips);

    public void UpdateSample(MeasurementSample sample) => _latest[sample.ChannelId] = sample;

    /// <summary>
    /// Отметить начало чтения канала. Вызывается планировщиком до обращения к источнику,
    /// чтобы UI мог показать «измеряется сейчас: канал N».
    /// </summary>
    public void BeginProbe(ChannelConfig channel)
    {
        Volatile.Write(ref _probeStartTimestamp, Stopwatch.GetTimestamp());
        Volatile.Write(ref _probe, new ActiveProbe(
            channel.Id,
            channel.Name,
            channel.Board,
            channel.CurrentChannel,
            IsReading: true,
            Ok: null,
            ElapsedMs: 0,
            DateTimeOffset.UtcNow));
    }

    /// <summary>Отметить завершение чтения: успех или таймаут, и сколько это заняло.</summary>
    public void CompleteProbe(bool ok)
    {
        var probe = Volatile.Read(ref _probe);
        if (probe is null)
            return;

        var elapsed = Stopwatch.GetElapsedTime(Volatile.Read(ref _probeStartTimestamp));
        Volatile.Write(ref _probe, probe with
        {
            IsReading = false,
            Ok = ok,
            ElapsedMs = elapsed.TotalMilliseconds,
            UpdatedAt = DateTimeOffset.UtcNow
        });
    }

    /// <summary>
    /// Снимок текущего опроса. Для идущего чтения длительность пересчитывается на момент
    /// вызова, поэтому UI видит живой счётчик, а не только итог прошлого чтения.
    /// </summary>
    public ActiveProbe? GetProbe()
    {
        var probe = Volatile.Read(ref _probe);
        if (probe is null || !probe.IsReading)
            return probe;

        var elapsed = Stopwatch.GetElapsedTime(Volatile.Read(ref _probeStartTimestamp));
        return probe with { ElapsedMs = elapsed.TotalMilliseconds };
    }

    /// <summary>Сбросить маячок (например, когда каналы выключены или источник остановлен).</summary>
    public void ClearProbe() => Volatile.Write(ref _probe, null);

    public void RemoveChannel(int channelId) => _latest.TryRemove(channelId, out _);

    public void ClearChannels() => _latest.Clear();

    public IReadOnlyList<MeasurementSample> GetLatest() =>
        _latest.Values.OrderBy(s => s.ChannelId).ToArray();

    public MeasurementSample? GetLatest(int channelId) =>
        _latest.TryGetValue(channelId, out var sample) ? sample : null;

    public void SetChips(IReadOnlyList<ChipSnapshot> chips) => Volatile.Write(ref _chips, chips);

    /// <summary>Снимки плат АЦП (датчики температуры) на момент последнего опроса.</summary>
    public IReadOnlyList<AdcBoardSnapshot> AdcBoards => Volatile.Read(ref _adcBoards);

    public void SetAdcBoards(IReadOnlyList<AdcBoardSnapshot> boards) => Volatile.Write(ref _adcBoards, boards);

    /// <summary>Сколько плат АЦП отвечает по шине.</summary>
    public int OnlineAdcBoards => AdcBoards.Count(board => board.Online);

    /// <summary>Сколько плат АЦП отдаёт осмысленные значения хотя бы по одному каналу.</summary>
    public int ValidAdcBoards => AdcBoards.Count(board => board.DataValid);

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
