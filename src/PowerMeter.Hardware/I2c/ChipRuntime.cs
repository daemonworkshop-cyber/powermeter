using PowerMeter.Core.I2c;
using PowerMeter.Core.Models;

namespace PowerMeter.Hardware.I2c;

/// <summary>Состояние чипа во время работы сервиса.</summary>
internal sealed class ChipRuntime
{
    public ChipRuntime(int index, ChipConfig config, Mpc23017Chip chip, int debounceSamples = 2)
    {
        Index = index;
        Config = config;
        Chip = chip;
        Debouncer = new InputDebouncer(debounceSamples);
    }

    public int Index { get; }

    public ChipConfig Config { get; set; }

    public Mpc23017Chip Chip { get; }

    /// <summary>Фильтр дребезга входных линий этого чипа.</summary>
    public InputDebouncer Debouncer { get; }

    public bool Initialized { get; set; }

    public bool Online { get; set; }

    public ushort Inputs { get; set; }

    public ushort Outputs { get; set; }

    public string? LastError { get; set; } = "Нет связи";

    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;

    public DateTimeOffset NextRetryAt { get; set; } = DateTimeOffset.MinValue;

    /// <summary>
    /// Сбрасывает фильтр входов: после переинициализации чипа и после ошибки шины
    /// первое прочитанное слово публикуется сразу, без окна подтверждения.
    /// </summary>
    public void ResetInputs()
    {
        Debouncer.Reset();
        Inputs = 0;
    }

    public int BoardId => Index / BoardService.ChipsPerBoard;

    public int Slot => Index % BoardService.ChipsPerBoard;

    public ChipSnapshot ToSnapshot()
    {
        var error = Config.Enabled ? LastError : "Отключён в настройках";
        return new ChipSnapshot(
            Config.Address,
            BoardId,
            Slot,
            Online,
            Config.Enabled,
            Inputs,
            Outputs,
            Config.DirectionMask,
            Config.InvertMask,
            error,
            UpdatedAt,
            Config.Mode,
            Config.LineLabels);
    }
}
