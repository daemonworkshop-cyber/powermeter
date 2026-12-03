using PowerMeter.Core.Models;

namespace PowerMeter.Core.Modbus;

/// <summary>
/// Карта регистров Modbus TCP. Полная таблица с множителями — в MODBUS.md.
///
/// Адреса ниже в десятичной системе (hex в скобках), нумерация 0-based.
///
/// Holding registers (функция 03):
///   0     (0x0000)      версия протокола (1)
///   1     (0x0001)      количество каналов
///   2     (0x0002)      количество онлайн-чипов
///   3     (0x0003)      состояние источника (0 stopped .. 4 failed)
///   4–5   (0x0004–05)   аптайм, секунды (uint32, младшее слово в 4)
///   6–7   (0x0006–07)   записано измерений (uint32, младшее слово в 6)
///   8–15  (0x0008–0F)   резерв
///   32 + chipIndex  (0x0020)  слово входов чипа (бит = линия, 1 = активна)
///   48 + chipIndex  (0x0030)  слово выходов чипа (записанное состояние реле)
///   64 + chipIndex  (0x0040)  статус чипа: bit0 включён, bit1 онлайн
///   256 + channelIndex * 8 (0x0100) — блок канала:
///     +0 V ×10 (0.1 В), +1 I ×10 (0.1 А), +2 P ×10 (0.1 Вт, int16),
///     +3 Q ×10 (0.1 вар, int16), +4 PF ×1000 (int16), +5 F ×100,
///     +6 статус, +7 резерв.
///
/// Coils 0..127 — выходы (chipIndex * 16 + pin), discrete inputs 0..127 — входы.
/// </summary>
public static class ModbusRegisterMap
{
    public const ushort ProtocolVersion = 1;
    public const int ChannelBase = 0x0100;
    public const int RegistersPerChannel = 8;
    public const int MaxChannels = 128;
    public const int ChannelStatusIndex = 6;

    public const ushort StatusValid = 0x0001;
    public const ushort StatusStale = 0x0002;
    public const ushort StatusNoData = 0x0004;

    public const int MaxChips = 8;
    public const int InputWordBase = 0x0020;
    public const int OutputWordBase = 0x0030;
    public const int ChipStatusBase = 0x0040;

    public const ushort ChipEnabled = 0x0001;
    public const ushort ChipOnline = 0x0002;

    public static int ChannelAddress(int channelIndex)
    {
        if (channelIndex is < 0 or >= MaxChannels)
            throw new ArgumentOutOfRangeException(nameof(channelIndex));
        return ChannelBase + channelIndex * RegistersPerChannel;
    }

    /// <summary>Адрес слова входов чипа (бит = линия, 1 = активна).</summary>
    public static int InputWordAddress(int chipIndex) => InputWordBase + EnsureChip(chipIndex);

    /// <summary>Адрес слова выходов чипа (записанное состояние реле).</summary>
    public static int OutputWordAddress(int chipIndex) => OutputWordBase + EnsureChip(chipIndex);

    /// <summary>Адрес регистра статуса чипа.</summary>
    public static int ChipStatusAddress(int chipIndex) => ChipStatusBase + EnsureChip(chipIndex);

    public static ushort EncodeChipStatus(bool enabled, bool online) =>
        (ushort)((enabled ? ChipEnabled : 0) | (online ? ChipOnline : 0));

    private static int EnsureChip(int chipIndex)
    {
        if (chipIndex is < 0 or >= MaxChips)
            throw new ArgumentOutOfRangeException(nameof(chipIndex));
        return chipIndex;
    }

    /// <summary>Кодирует измерение в 8 регистров канала.</summary>
    public static ushort[] EncodeChannel(MeasurementSample? sample, bool stale = false)
    {
        var registers = new ushort[RegistersPerChannel];
        if (sample is null)
        {
            registers[ChannelStatusIndex] = StatusNoData;
            return registers;
        }

        registers[0] = EncodeUnsigned(sample.Voltage * 10.0);
        registers[1] = EncodeUnsigned(sample.Current * 10.0);
        registers[2] = unchecked((ushort)EncodeSigned(sample.ActivePower * 10.0));
        registers[3] = unchecked((ushort)EncodeSigned(sample.ReactivePower * 10.0));
        registers[4] = unchecked((ushort)EncodeSigned(sample.PowerFactor * 1000.0));
        registers[5] = EncodeUnsigned(sample.Frequency * 100.0);
        registers[ChannelStatusIndex] = (ushort)(StatusValid | (stale ? StatusStale : 0));
        return registers;
    }

    private static ushort EncodeUnsigned(double value)
    {
        var rounded = Math.Round(value, MidpointRounding.AwayFromZero);
        if (double.IsNaN(rounded) || rounded <= 0) return 0;
        if (rounded >= ushort.MaxValue) return ushort.MaxValue;
        return (ushort)rounded;
    }

    private static short EncodeSigned(double value)
    {
        var rounded = Math.Round(value, MidpointRounding.AwayFromZero);
        if (double.IsNaN(rounded)) return 0;
        if (rounded > short.MaxValue) return short.MaxValue;
        if (rounded < short.MinValue) return short.MinValue;
        return (short)rounded;
    }
}
