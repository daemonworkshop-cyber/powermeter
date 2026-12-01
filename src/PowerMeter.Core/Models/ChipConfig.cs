namespace PowerMeter.Core.Models;

/// <summary>
/// Конфигурация одного чипа MCP23017 на шине I2C.
/// </summary>
public sealed class ChipConfig
{
    /// <summary>Адрес на шине I2C (0x20..0x27 для MCP23017 с BASE = 0x20).</summary>
    public int Address { get; set; }

    /// <summary>Чип опрашивается сервисом. Отключённый чип остаётся в конфигурации, но не трогает шину.</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>1 = линия работает на выход, 0 = вход. 16 бит: порт A в младшем байте.</summary>
    public ushort DirectionMask { get; set; }

    /// <summary>1 = инвертировать значение линии (IPOL).</summary>
    public ushort InvertMask { get; set; }

    /// <summary>Последнее записанное состояние выходов (OLAT), восстанавливается после рестарта.</summary>
    public ushort OutputState { get; set; }

    public ChipConfig Clone() => new()
    {
        Address = Address,
        Enabled = Enabled,
        DirectionMask = DirectionMask,
        InvertMask = InvertMask,
        OutputState = OutputState
    };
}
