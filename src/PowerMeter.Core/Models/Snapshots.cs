namespace PowerMeter.Core.Models;

public enum MeasurementSourceState
{
    Stopped = 0,
    Starting = 1,
    Ready = 2,
    Degraded = 3,
    Failed = 4
}

public sealed record MeasurementSourceHealth(
    string Name,
    MeasurementSourceState State,
    string? Message,
    DateTimeOffset UpdatedAt)
{
    public static MeasurementSourceHealth Stopped(string name) =>
        new(name, MeasurementSourceState.Stopped, null, DateTimeOffset.UtcNow);
}

/// <summary>Состояние одного чипа MCP23017.</summary>
public sealed record ChipSnapshot(
    int Address,
    int BoardId,
    int Slot,
    bool Online,
    bool Enabled,
    ushort Inputs,
    ushort Outputs,
    ushort DirectionMask,
    ushort InvertMask,
    string? LastError,
    DateTimeOffset UpdatedAt,
    GpioChipMode Mode = GpioChipMode.Output,
    IReadOnlyList<string>? LineLabels = null,
    ushort OutputInvertMask = 0)
{
    /// <summary>Подпись линии или пустая строка, если она не задана.</summary>
    public string GetLabel(int pin) =>
        LineLabels is not null && pin >= 0 && pin < LineLabels.Count
            ? LineLabels[pin]
            : string.Empty;
}

/// <summary>Плата = два чипа по 16 линий (32 линии).</summary>
public sealed record BoardSnapshot(
    int BoardId,
    IReadOnlyList<ChipSnapshot> Chips)
{
    public bool Online => Chips.Any(c => c.Online);
    public int OnlineChips => Chips.Count(c => c.Online);
}
