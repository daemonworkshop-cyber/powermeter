using PowerMeter.Core.Abstractions;
using PowerMeter.Core.Models;

namespace PowerMeter.Hardware.I2c;

/// <summary>
/// Драйвер MCP23017 в режиме BANK = 0. Порт A — младший байт, порт B — старший,
/// что совпадает с порядком битов в прототипе CS/i2c.cs.
/// </summary>
public sealed class Mpc23017Chip
{
    public const byte RegisterIodirA = 0x00;
    public const byte RegisterIodirB = 0x01;
    public const byte RegisterIpolA = 0x02;
    public const byte RegisterIpolB = 0x03;
    public const byte RegisterGppuA = 0x0C;
    public const byte RegisterGppuB = 0x0D;
    public const byte RegisterGpioA = 0x12;
    public const byte RegisterGpioB = 0x13;
    public const byte RegisterOlatA = 0x14;
    public const byte RegisterOlatB = 0x15;

    private readonly II2cBus _bus;

    public Mpc23017Chip(II2cBus bus, int address)
    {
        _bus = bus;
        Address = address;
    }

    public int Address { get; }

    /// <summary>
    /// Настраивает направления, инверсию и восстанавливает состояние выходов.
    /// IODIR: 1 = вход, поэтому маска направлений инвертируется.
    /// </summary>
    public void Initialize(ChipConfig config)
    {
        var iodir = (ushort)(~config.EffectiveDirectionMask & 0xFFFF);

        WritePair(RegisterIodirA, iodir);

        // GPPU пишется нулём всегда: у MCP23017 есть только подтяжка к плюсу,
        // а платы с активным высоким уровнем сами держат низкий в неактивном
        // состоянии. С включённой подтяжкой оба состояния читаются как 1.
        // Регистр нужно сбросить явно — чип помнит прежнее значение до снятия питания.
        WritePair(RegisterGppuA, 0);
        WritePair(RegisterIpolA, config.InvertMask);

        // В режиме «только чтение» выходы не используются: держим защёлку в нуле,
        // чтобы при случайном переводе линии в выход не поднять её высоко.
        // На плате с активным низким уровнем нулевая защёлка включает все реле,
        // поэтому инверсия применяется и здесь, а не только при переключении.
        var logical = config.Mode == GpioChipMode.Input ? (ushort)0 : config.OutputState;
        WritePair(RegisterOlatA, config.ToPhysicalOutputs(logical));
    }

    /// <summary>
    /// Сколько раз подряд читать линии для подтверждения. Импульсы наводки длятся
    /// до ~14 мс, поэтому окно из девяти отсчётов через 4 мс (около 32 мс) их
    /// перекрывает: импульс занимает меньше половины отсчётов, и большинство
    /// по каждому биту остаётся верным.
    /// </summary>
    public const int ConfirmReads = 9;

    /// <summary>Пауза между подтверждающими отсчётами, мс.</summary>
    public const int ConfirmGapMs = 4;

    /// <summary>Читает 16 линий с подтверждением (см. <see cref="TryReadInputs"/>).</summary>
    public ushort ReadInputs() => ReadInputs(ConfirmReads, ConfirmGapMs);

    /// <summary>
    /// Читает линии несколько раз и возвращает побитовое большинство.
    /// Нужен для диагностики: показывает «сырое» значение даже при помехе.
    /// </summary>
    public ushort ReadInputs(int samples, int gapMs)
    {
        if (samples <= 1)
            return ReadOnce();

        Span<ushort> values = stackalloc ushort[samples];
        ReadSamples(values, gapMs);

        var threshold = samples / 2 + 1;
        ushort result = 0;
        for (var bit = 0; bit < 16; bit++)
        {
            var ones = 0;
            for (var index = 0; index < samples; index++)
            {
                if (((values[index] >> bit) & 1) != 0)
                    ones++;
            }

            if (ones >= threshold)
                result |= (ushort)(1 << bit);
        }

        return result;
    }

    private void ReadSamples(Span<ushort> values, int gapMs)
    {
        for (var index = 0; index < values.Length; index++)
        {
            if (index > 0 && gapMs > 0)
                Thread.Sleep(gapMs);

            values[index] = ReadOnce();
        }
    }

    private ushort ReadOnce()
    {
        var buffer = _bus.WriteRead(Address, new[] { RegisterGpioA }, 2);
        return (ushort)(buffer[0] | (buffer[1] << 8));
    }

    /// <summary>
    /// Записывает логическое состояние выходов. <paramref name="outputInvertMask"/> —
    /// линии с активным низким уровнем: для них физический уровень инвертируется,
    /// иначе «выключенное» реле на такой плате осталось бы замкнутым.
    /// </summary>
    public void WriteOutputs(ushort value, ushort outputInvertMask = 0)
    {
        WritePair(RegisterOlatA, (ushort)(value ^ outputInvertMask));
    }

    /// <summary>Запись пары регистров A/B одной транзакцией (SEQOP = 0).</summary>
    private void WritePair(byte registerA, ushort value)
    {
        _bus.Write(Address, new[]
        {
            registerA,
            (byte)(value & 0xFF),
            (byte)((value >> 8) & 0xFF)
        });
    }
}
