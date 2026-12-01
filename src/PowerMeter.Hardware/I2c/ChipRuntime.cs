using PowerMeter.Core.Models;

namespace PowerMeter.Hardware.I2c;

/// <summary>Состояние чипа во время работы сервиса.</summary>
internal sealed class ChipRuntime
{
    public ChipRuntime(int index, ChipConfig config, Mpc23017Chip chip)
    {
        Index = index;
        Config = config;
        Chip = chip;
    }

    public int Index { get; }

    public ChipConfig Config { get; set; }

    public Mpc23017Chip Chip { get; }

    public bool Initialized { get; set; }

    public bool Online { get; set; }

    public ushort Inputs { get; set; }

    public ushort Outputs { get; set; }

    public string? LastError { get; set; } = "Нет связи";

    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;

    public DateTimeOffset NextRetryAt { get; set; } = DateTimeOffset.MinValue;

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
            UpdatedAt);
    }
}
