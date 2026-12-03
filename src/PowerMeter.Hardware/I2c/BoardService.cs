using Microsoft.Extensions.Logging;
using PowerMeter.Core.Abstractions;
using PowerMeter.Core.Models;

namespace PowerMeter.Hardware.I2c;

/// <summary>
/// Владелец всех чипов на шине: применяет конфигурацию, опрашивает платы и переключает выходы.
/// Доступ к шине сериализуется, потому что I2C не допускает параллельных транзакций.
/// </summary>
public sealed class BoardService : IDisposable
{
    public const int LinesPerChip = 16;
    public const int ChipsPerBoard = 2;
    public const int MaxChips = 8;
    public static readonly TimeSpan RetryDelay = TimeSpan.FromSeconds(5);

    private readonly II2cBus _bus;
    private readonly ILogger<BoardService> _logger;
    private readonly I2cBusLock _busLock;
    private readonly bool _ownsBusLock;
    private readonly List<ChipRuntime> _chips = new();
    private readonly List<DigitalBoard> _boards = new();

    private int _firstAddress = 0x20;
    private bool _enabled = true;
    private bool _disposed;

    /// <param name="busLock">
    /// Общий семафор шины: его же использует опрос плат АЦП, поэтому транзакции
    /// MCP23017 и MCP3424 не пересекаются. Без него создаётся собственный.
    /// </param>
    public BoardService(II2cBus bus, ILogger<BoardService> logger, I2cBusLock? busLock = null)
    {
        _bus = bus;
        _logger = logger;
        _busLock = busLock ?? new I2cBusLock();
        _ownsBusLock = busLock is null;
    }

    public IReadOnlyList<ChipSnapshot> Snapshots { get; private set; } = Array.Empty<ChipSnapshot>();

    public int ChipCount => _chips.Count;

    public int LinesCount => _chips.Count * LinesPerChip;

    /// <summary>Применяет конфигурацию чипов. Состояние выходов восстанавливается при инициализации.</summary>
    /// <param name="debounceSamples">Сколько одинаковых опросов подряд подтверждают смену входа.</param>
    /// <param name="debounceMs">Минимальное время стабильности смены входа, мс.</param>
    public void ApplyConfiguration(
        IEnumerable<ChipConfig> configs,
        int firstAddress,
        int chipCount,
        bool enabled,
        int debounceSamples = 2,
        int debounceMs = 250)
    {
        ThrowIfDisposed();

        var byAddress = configs
            .GroupBy(c => c.Address)
            .ToDictionary(g => g.Key, g => g.Last().Clone());

        var gate = WaitForBus();
        if (!gate)
            return;

        try
        {
            _enabled = enabled;
            _firstAddress = firstAddress;
            _chips.Clear();
            _boards.Clear();

            for (var index = 0; index < chipCount; index++)
            {
                var address = firstAddress + index;
                var config = byAddress.TryGetValue(address, out var existing)
                    ? existing
                    : new ChipConfig { Address = address, Enabled = false };

                _chips.Add(new ChipRuntime(index, config, new Mpc23017Chip(_bus, address), debounceSamples, debounceMs));
            }

            for (var index = 0; index < _chips.Count; index += ChipsPerBoard)
            {
                var slice = _chips.Skip(index).Take(ChipsPerBoard).ToArray();
                _boards.Add(new DigitalBoard(index / ChipsPerBoard, slice));
            }

            _logger.LogInformation(
                "Конфигурация плат: {ChipCount} чипов с 0x{First:X2}, опрос {State}, антидребезг {Debounce}",
                _chips.Count,
                firstAddress,
                enabled ? "включён" : "выключен",
                debounceSamples <= 1 && debounceMs <= 0
                    ? "выключен"
                    : $"{debounceSamples} отсчёта / {debounceMs} мс");
        }
        finally
        {
            _busLock.Release();
        }
    }

    /// <summary>Опрашивает все платы. Возвращает актуальные снимки чипов.</summary>
    public IReadOnlyList<ChipSnapshot> Poll()
    {
        if (_disposed)
            return Snapshots;

        if (!_busLock.Wait(2000))
        {
            _logger.LogWarning("Опрос I2C пропущен: шина занята");
            return Snapshots;
        }

        try
        {
            if (!_enabled)
            {
                var now = DateTimeOffset.UtcNow;
                var offline = _chips
                    .Select(c => new ChipSnapshot(
                        c.Config.Address, c.BoardId, c.Slot, false, c.Config.Enabled,
                        0, c.Config.OutputState,
                        c.Config.DirectionMask, c.Config.InvertMask, "I2C отключён в настройках", now,
                        c.Config.Mode, c.Config.LineLabels, c.Config.OutputInvertMask))
                    .ToArray();
                Snapshots = offline;
                return Snapshots;
            }

            var snapshots = new List<ChipSnapshot>(_chips.Count);
            foreach (var board in _boards)
                snapshots.AddRange(board.Poll());

            Snapshots = snapshots;
            return Snapshots;
        }
        finally
        {
            _busLock.Release();
        }
    }

    /// <summary>Записывает состояние выходов чипа. Линии, настроенные как вход, не меняются.</summary>
    public bool SetOutput(int address, ushort value)
    {
        ThrowIfDisposed();

        if (!_busLock.Wait(2000))
            return false;

        try
        {
            var chip = _chips.FirstOrDefault(c => c.Config.Address == address);
            if (chip is null)
                return false;

            return WriteOutputCore(chip, value);
        }
        finally
        {
            _busLock.Release();
        }
    }

    /// <summary>Переключает одну линию по индексу чипа и пину.</summary>
    public bool SetCoil(int chipIndex, int pin, bool state)
    {
        ThrowIfDisposed();

        if (pin is < 0 or >= LinesPerChip)
            return false;

        if (!_busLock.Wait(2000))
            return false;

        try
        {
            if (chipIndex < 0 || chipIndex >= _chips.Count)
                return false;

            var chip = _chips[chipIndex];
            var mask = (ushort)(1 << pin);
            if ((chip.Config.EffectiveDirectionMask & mask) == 0)
                return false;

            var value = state
                ? (ushort)(chip.Config.OutputState | mask)
                : (ushort)(chip.Config.OutputState & ~mask);

            return WriteOutputCore(chip, value);
        }
        finally
        {
            _busLock.Release();
        }
    }

    /// <summary>Сбрасывает кэш устройств и заставляет заново инициализировать все чипы.</summary>
    public IReadOnlyList<ChipSnapshot> Rescan()
    {
        ThrowIfDisposed();

        if (_bus is SystemDeviceI2cBus systemBus)
        {
            foreach (var chip in _chips)
                systemBus.ResetDevice(chip.Config.Address);
        }

        if (_busLock.Wait(2000))
        {
            try
            {
                foreach (var chip in _chips)
                {
                    chip.Initialized = false;
                    chip.NextRetryAt = DateTimeOffset.MinValue;
                }
            }
            finally
            {
                _busLock.Release();
            }
        }

        return Poll();
    }

    public ChipSnapshot? GetSnapshot(int address) =>
        Snapshots.FirstOrDefault(c => c.Address == address);

    public bool IsOutputLine(int address, int pin)
    {
        var chip = _chips.FirstOrDefault(c => c.Config.Address == address);
        return chip is not null && (chip.Config.EffectiveDirectionMask & (1 << pin)) != 0;
    }

    /// <summary>Индекс чипа в конфигурации по адресу I2C.</summary>
    public int? GetChipIndex(int address)
    {
        var chip = _chips.FirstOrDefault(c => c.Config.Address == address);
        return chip?.Index;
    }

    /// <summary>Адрес I2C по индексу чипа.</summary>
    public int? GetAddress(int chipIndex) =>
        chipIndex >= 0 && chipIndex < _chips.Count ? _chips[chipIndex].Config.Address : null;

    /// <summary>Текущее записанное состояние выходов чипа.</summary>
    public ushort GetOutputState(int chipIndex) =>
        chipIndex >= 0 && chipIndex < _chips.Count ? _chips[chipIndex].Config.OutputState : (ushort)0;

    public static bool TryMapCoil(int coilIndex, out int chipIndex, out int pin)
    {
        chipIndex = coilIndex / LinesPerChip;
        pin = coilIndex % LinesPerChip;
        return coilIndex >= 0 && chipIndex < MaxChips;
    }

    public static int ToCoilIndex(int chipIndex, int pin) => chipIndex * LinesPerChip + pin;

    private bool WriteOutputCore(ChipRuntime chip, ushort value)
    {
        var directionMask = chip.Config.EffectiveDirectionMask;
        if (directionMask == 0)
        {
            _logger.LogWarning(
                "Чип 0x{Address:X2}: нет выходных линий (режим {Mode}, маска направления 0x{Mask:X4})",
                chip.Config.Address,
                chip.Config.Mode,
                chip.Config.DirectionMask);
            return false;
        }

        var writable = (ushort)(value & directionMask);

        try
        {
            if (!chip.Initialized)
            {
                chip.Chip.Initialize(chip.Config);
                chip.Initialized = true;
            }

            chip.Chip.WriteOutputs(writable, chip.Config.EffectiveOutputInvertMask);
            chip.Config.OutputState = writable;
            chip.Outputs = writable;
            chip.Online = true;
            chip.LastError = null;
            return true;
        }
        catch (Exception ex)
        {
            chip.Online = false;
            chip.Initialized = false;
            chip.LastError = ex.Message;
            chip.NextRetryAt = DateTimeOffset.UtcNow + RetryDelay;
            _logger.LogWarning(ex, "Чип 0x{Address:X2}: ошибка записи выходов", chip.Config.Address);
            return false;
        }
    }

    private bool WaitForBus() => _busLock.Wait(5000);

    private void ThrowIfDisposed() => ObjectDisposedException.ThrowIf(_disposed, this);

    public void Dispose()
    {
        if (_disposed)
            return;

        _disposed = true;
        if (_ownsBusLock)
            _busLock.Dispose();
    }
}
