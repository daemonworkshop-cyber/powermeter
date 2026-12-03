namespace PowerMeter.Core.Models;

/// <summary>Назначение платы расширения.</summary>
public enum GpioChipMode
{
    /// <summary>Только чтение: все 16 линий работают как входы, запись выходов запрещена.</summary>
    Input = 0,

    /// <summary>Управление: линии из <see cref="ChipConfig.DirectionMask"/> работают как выходы.</summary>
    Output = 1
}

/// <summary>
/// Конфигурация одного чипа MCP23017 на шине I2C.
/// </summary>
public sealed class ChipConfig
{
    /// <summary>Линий на чипе MCP23017.</summary>
    public const int LineCount = 16;

    /// <summary>Предельная длина подписи линии: длинные подписи не влезают в скаду и на дашборд.</summary>
    public const int MaxLabelLength = 32;

    /// <summary>Адрес на шине I2C (0x20..0x27 для MCP23017 с BASE = 0x20).</summary>
    public int Address { get; set; }

    /// <summary>Чип опрашивается сервисом. Отключённый чип остаётся в конфигурации, но не трогает шину.</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>
    /// Назначение платы. В режиме <see cref="GpioChipMode.Input"/> маска направления
    /// сохраняется, но не применяется — чип целиком работает на чтение.
    /// </summary>
    public GpioChipMode Mode { get; set; } = GpioChipMode.Output;

    /// <summary>1 = линия работает на выход, 0 = вход. 16 бит: порт A в младшем байте.</summary>
    public ushort DirectionMask { get; set; }

    /// <summary>1 = инвертировать значение линии (IPOL).</summary>
    public ushort InvertMask { get; set; }

    /// <summary>
    /// 1 = выходная линия управляется активным низким уровнем (плата реле «low level»).
    /// <see cref="OutputState"/> всегда хранит логическое состояние («реле включено»),
    /// а физический уровень считается как <c>логическое ^ маска</c> в пределах выходных линий.
    /// Без этого на плате с активным низким уровнем запись нуля в OLAT включает все реле
    /// сразу после старта.
    /// </summary>
    public ushort OutputInvertMask { get; set; }

    /// <summary>Последнее записанное состояние выходов (OLAT), восстанавливается после рестарта.</summary>
    public ushort OutputState { get; set; }

    /// <summary>
    /// Маска, которая реально применяется к чипу: в режиме <see cref="GpioChipMode.Input"/>
    /// все линии — входы, независимо от сохранённой маски.
    /// </summary>
    public ushort EffectiveDirectionMask =>
        Mode == GpioChipMode.Input ? (ushort)0 : DirectionMask;

    /// <summary>
    /// Инверсия, которая реально применяется: только по выходным линиям.
    /// Входные биты в маске инверсии выходов смысла не имеют и игнорируются.
    /// </summary>
    public ushort EffectiveOutputInvertMask => (ushort)(OutputInvertMask & EffectiveDirectionMask);

    /// <summary>Физическое значение для OLAT по логическому состоянию выходов.</summary>
    public ushort ToPhysicalOutputs(ushort logical) =>
        (ushort)(logical ^ EffectiveOutputInvertMask);

    /// <summary>
    /// Подписи линий: что подключено к каждой из 16 линий («Насос», «Освещение» и т.п.).
    /// Пустая строка — линия без подписи. Хранится в конфигурации, попадает в UI и скаду.
    /// </summary>
    public List<string> LineLabels { get; set; } = new();

    /// <summary>Подпись линии или пустая строка, если она не задана.</summary>
    public string GetLabel(int pin) =>
        pin >= 0 && pin < LineLabels.Count ? LineLabels[pin] : string.Empty;

    /// <summary>Приводит список подписей к 16 элементам: обрезка пробелов и ограничение длины.</summary>
    public void NormalizeLabels()
    {
        LineLabels ??= new List<string>();

        var normalized = new List<string>(LineCount);
        for (var pin = 0; pin < LineCount; pin++)
        {
            var source = pin < LineLabels.Count ? LineLabels[pin] : null;
            var value = (source ?? string.Empty).Trim();
            if (value.Length > MaxLabelLength)
                value = value[..MaxLabelLength];
            normalized.Add(value);
        }

        LineLabels = normalized;
    }

    public ChipConfig Clone()
    {
        var clone = new ChipConfig
        {
            Address = Address,
            Enabled = Enabled,
            Mode = Mode,
            DirectionMask = DirectionMask,
            InvertMask = InvertMask,
            OutputInvertMask = OutputInvertMask,
            OutputState = OutputState,
            LineLabels = new List<string>(LineLabels ?? new List<string>())
        };

        return clone;
    }
}
