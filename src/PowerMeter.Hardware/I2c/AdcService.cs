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

        var byAddress = configs
            .GroupBy(board => board.Address)
            .ToDictionary(group => group.Key, group => group.Last().Clone());

        _enabled = enabled;
        _boards.Clear();

        for (var index = 0; index < count; index++)
        {
            var address = firstAddress + index;
            var config = byAddress.TryGetValue(address, out var existing)
                ? existing
                : new AdcBoardConfig { Address = address, Enabled = true };

            config.Normalize();
            _boards.Add(new AdcRuntime(config, new Mcp3424Chip(_bus, address)));
        }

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
                    false,
                    board.Config.Enabled,
                    board.Config.Sensor,
                    Array.Empty<AdcChannelSnapshot>(),
                    "Опрос I2C отключён в настройках",
                    DateTimeOffset.UtcNow))
                .ToArray();
            return Snapshots;
        }

        if (!_busLock.Wait(LockTimeoutMs))
        {
            _logger.LogWarning("Опрос плат АЦП пропущен: шина I2C занята");
            return Snapshots;
        }

        try
        {
            var result = new List<AdcBoardSnapshot>(_boards.Count);

            foreach (var board in _boards)
            {
                if (!board.Config.Enabled)
                {
                    board.Snapshot = AdcBoardSnapshot.Disabled(board.Config);
                    result.Add(board.Snapshot);
                    continue;
                }

                try
                {
                    var channels = board.Chip.ReadAll(board.Config);
                    var valid = channels.Any(channel => channel.Valid);

                    board.Snapshot = new AdcBoardSnapshot(
                        board.Config.Address,
                        valid,
                        true,
                        board.Config.Sensor,
                        channels,
                        valid ? null : channels.FirstOrDefault(channel => channel.Error is not null)?.Error,
                        DateTimeOffset.UtcNow);

                    board.LastError = valid ? null : board.Snapshot.LastError;
                }
                catch (Exception ex)
                {
                    board.LastError = ex.Message;
                    board.Snapshot = AdcBoardSnapshot.Failed(board.Config, ex.Message);
                    _logger.LogWarning(ex, "Плата АЦП 0x{Address:X2}: ошибка опроса", board.Config.Address);
                }

                result.Add(board.Snapshot);
            }

            Snapshots = result;
            return Snapshots;
        }
        finally
        {
            _busLock.Release();
        }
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
