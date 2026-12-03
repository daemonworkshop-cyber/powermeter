using PowerMeter.Core.Abstractions;
using PowerMeter.Core.Models;

namespace PowerMeter.Hardware.I2c;

/// <summary>
/// Логическая плата: два чипа MCP23017 по 16 линий. Порт A первого чипа — линии 0..7,
/// порт B — 8..15, второй чип продолжает с 16.
/// </summary>
public sealed class DigitalBoard : IDigitalBoard
{
    private readonly ChipRuntime[] _chips;

    internal DigitalBoard(int boardId, ChipRuntime[] chips)
    {
        BoardId = boardId;
        _chips = chips;
    }

    public int BoardId { get; }

    public IReadOnlyList<ChipSnapshot> Poll()
    {
        var snapshots = new ChipSnapshot[_chips.Length];
        for (var i = 0; i < _chips.Length; i++)
            snapshots[i] = PollChip(_chips[i]);
        return snapshots;
    }

    public void SetOutput(int address, ushort value)
    {
        var chip = _chips.FirstOrDefault(c => c.Config.Address == address)
                   ?? throw new InvalidOperationException($"Чип 0x{address:X2} не входит в плату {BoardId}.");

        chip.Chip.WriteOutputs(value, chip.Config.EffectiveOutputInvertMask);
        chip.Config.OutputState = value;
        chip.Outputs = value;
    }

    private static ChipSnapshot PollChip(ChipRuntime chip)
    {
        chip.UpdatedAt = DateTimeOffset.UtcNow;

        if (!chip.Config.Enabled)
        {
            chip.Online = false;
            chip.LastError = "Отключён в настройках";
            chip.ResetInputs();
            return chip.ToSnapshot();
        }

        if (chip.UpdatedAt < chip.NextRetryAt)
            return chip.ToSnapshot();

        try
        {
            if (!chip.Initialized)
            {
                chip.Chip.Initialize(chip.Config);
                chip.Initialized = true;
                // Накопленные отсчёты сбрасываем, но последнее подтверждённое
                // состояние оставляем: иначе первое «сырое» чтение после
                // переинициализации могло быть выбросом помехи.
                chip.ResetInputs(keepState: true);
            }

            // Чтение подтверждается несколькими отсчётами с побитовым большинством:
            // короткие импульсы наводки (до ~14 мс) занимают меньше половины окна
            // и не меняют результат. Дальше значение проходит фильтр по времени.
            var debounceMask = (ushort)(~chip.Config.EffectiveDirectionMask & 0xFFFF);
            chip.Inputs = chip.Debouncer.Filter(chip.Chip.ReadInputs(), debounceMask);
            chip.Outputs = chip.Config.OutputState;
            chip.Online = true;
            chip.LastError = null;
            chip.NextRetryAt = DateTimeOffset.MinValue;
        }
        catch (Exception ex)
        {
            chip.Online = false;
            chip.Initialized = false;
            chip.LastError = ex.Message;
            chip.NextRetryAt = DateTimeOffset.UtcNow + BoardService.RetryDelay;
            // Состояние входов сохраняем: краткий сбой шины не должен
            // выглядеть как «все входы выключились».
            chip.ResetInputs(keepState: true);
        }

        return chip.ToSnapshot();
    }
}
