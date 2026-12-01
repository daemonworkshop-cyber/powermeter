using PowerMeter.Core.Models;

namespace PowerMeter.Core.Abstractions;

/// <summary>
/// Плата дискретных входов/выходов. Реализация по умолчанию — пара MCP23017,
/// интерфейс оставляет место для других расширителей.
/// </summary>
public interface IDigitalBoard
{
    int BoardId { get; }

    IReadOnlyList<ChipSnapshot> Poll();

    void SetOutput(int address, ushort value);
}
