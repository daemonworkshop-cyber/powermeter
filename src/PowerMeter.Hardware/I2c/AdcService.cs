using Microsoft.Extensions.Logging;
using PowerMeter.Core.Abstractions;
using PowerMeter.Core.Models;

namespace PowerMeter.Hardware.I2c;

/// <summary>
/// Владелец плат АЦП (MCP3424): применяет конфигурацию, опрашивает каналы
/// и публикует снимки. Доступ к шине берёт через общий <see cref="I2cBusLock"/>,
/// поэтому опрос АЦП не пересекается с опросом плат реле.
/// </summary>
public sealed class AdcService : IDisposable
{
    private const int LockTimeoutMs = 10_000;

    private readonly II2cBus _bus;
    private readonly I2cBusLock _busLock;
    private readonly ILogger<AdcService> _logger;
    private readonly List<AdcRuntime> _boards = new();

    private bool _enabled = true;
    private bool _disposed;

    public AdcService(II2cBus bus, I2cBusLock busLock, ILogger<AdcService> logger)
    {
        _bus = bus;
        _busLock = busLock;
        _logger = logger;
    }

    /// <summary>Последние снимки плат (в порядке адресов).</summary>
    public IReadOnlyList<AdcBoardSnapshot> Snapshots { get; private set; } = Array.Empty<AdcBoardSnapshot>();

    /// <summary>Текущие конфигурации плат — источник истины для API и настроек.</summary>
    public IReadOnlyList<AdcBoardConfig> Configs => _boards.Select(board => board.Config).ToArray();

    /// <summary>Минимальный интервал опроса с учётом самой медленной включённой платы.</summary>
    public int MinimumPollIntervalMs
    {
        get
        {
            var enabled = _boards.Where(board => board.Config.Enabled).ToArray();
            return enabled.Length == 0
                ? 0
                : enabled.Max(board => board.Config.MinimumPollIntervalMs);
        }
    }

    /// <summary>Применяет конфигурацию: пересоздаёт список плат по адресам из настроек.</summary>
    public void ApplyConfiguration(
        IEnumerable<AdcBoardConfig> configs,
        int firstAddress,
        int count,
        bool enabled)
    {
        ThrowIfDisposed();

        _enabled = enabled;
        _boards.Clear();

        // Тот же раскрыватель диапазона, что и в конфигурации: платы на адресах
        // firstAddress..+count-1, поверх — сохранённые настройки.
        foreach (var config in AdcBoardConfig.ExpandRange(configs, firstAddress, count))
            _boards.Add(new AdcRuntime(config, new Mcp3424Chip(_bus, config.Address)));

        _logger.LogInformation(
            "Платы АЦП: {Count} адресов с 0x{First:X2}, опрос {State}",
            _boards.Count,
            firstAddress,
            enabled ? "включён" : "выключен");
    }

    /// <summary>Опрашивает включённые платы. Возвращает снимки; ошибка одной платы не роняет остальные.</summary>
    public IReadOnlyList<AdcBoardSnapshot> Poll()
    {
        if (_disposed)
            return Snapshots;

        if (!_enabled)
        {
            // I2C выключен глобально — это не «плата отключена в настройках»,
            // а «опрос выключен», иначе в интерфейсе легко спутать причины.
            Snapshots = _boards
                .Select(board => new AdcBoardSnapshot(
                    board.Config.Address,
                    Online: false,
                    DataValid: false,
                    board.Config.Enabled,
                    board.Config.Sensor,
                    Array.Empty<AdcChannelSnapshot>(),
                    "Опрос I2C отключён в настройках",
                    DateTimeOffset.UtcNow))
                .ToArray();
            return Snapshots;
        }

        var result = new List<AdcBoardSnapshot>(_boards.Count);

        foreach (var board in _boards)
            result.Add(PollBoard(board));

        Snapshots = result;
        return Snapshots;
    }

    /// <summary>
    /// Опрашивает одну плату, беря блокировку шины только на неё: конверсия
    /// 18-бит занимает ~267 мс на канал, и полный круг по восьми платам держал бы
    /// шину секундами, не давая опросить платы реле.
    /// </summary>
    private AdcBoardSnapshot PollBoard(AdcRuntime board)
    {
        if (!board.Config.Enabled)
            return board.Snapshot = AdcBoardSnapshot.Disabled(board.Config);

        if (!_busLock.Wait(LockTimeoutMs))
            return board.Snapshot = AdcBoardSnapshot.Failed(board.Config, "Шина I2C занята платами реле");

        try
        {
            var channels = board.Chip.ReadAll(board.Config);
            var valid = channels.Any(channel => channel.Valid);

            // «На связи» — хотя бы один канал обменялся с платой без сбоя шины.
            // Если все четыре упали с I/O-ошибкой, платы на адресе нет, и это
            // именно «нет связи», а не «датчик не подключён».
            var responded = channels.Any(channel => !channel.IoError);

            board.Snapshot = new AdcBoardSnapshot(
                board.Config.Address,
                Online: responded,
                DataValid: valid,
                Enabled: true,
                board.Config.Sensor,
                channels,
                valid
                    ? null
                    : channels.FirstOrDefault(channel => !channel.IoError && channel.Error is not null)?.Error
                      ?? channels.FirstOrDefault(channel => channel.Error is not null)?.Error,
                DateTimeOffset.UtcNow);

            board.LastError = valid ? null : board.Snapshot.LastError;
        }
        catch (Exception ex)
        {
            board.LastError = ex.Message;
            board.Snapshot = AdcBoardSnapshot.Failed(board.Config, ex.Message);
            _logger.LogWarning(ex, "Плата АЦП 0x{Address:X2}: ошибка опроса", board.Config.Address);
        }
        finally
        {
            _busLock.Release();
        }

        return board.Snapshot;
    }

    /// <summary>Сбрасывает открытые устройства, чтобы следующий опрос пересоздал их (после замены платы).</summary>
    public IReadOnlyList<AdcBoardSnapshot> Rescan()
    {
        ThrowIfDisposed();

        if (_bus is SystemDeviceI2cBus systemBus)
        {
            foreach (var board in _boards)
                systemBus.ResetDevice(board.Config.Address);
        }

        return Poll();
    }

    private void ThrowIfDisposed() => ObjectDisposedException.ThrowIf(_disposed, this);

    public void Dispose() => _disposed = true;

    /// <summary>Состояние платы во время работы сервиса.</summary>
    private sealed class AdcRuntime
    {
        public AdcRuntime(AdcBoardConfig config, Mcp3424Chip chip)
        {
            Config = config;
            Chip = chip;
        }

        public AdcBoardConfig Config { get; }

        public Mcp3424Chip Chip { get; }

        public AdcBoardSnapshot? Snapshot { get; set; }

        public string? LastError { get; set; }
    }
}
