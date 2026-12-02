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
        var outputs = config.Mode == GpioChipMode.Input ? (ushort)0 : config.OutputState;
        WritePair(RegisterOlatA, outputs);
    }

    /// <summary>Читает 16 линий: порт A в младшем байте, порт B в старшем.</summary>
    public ushort ReadInputs()
    {
        var buffer = _bus.WriteRead(Address, new[] { RegisterGpioA }, 2);
        return (ushort)(buffer[0] | (buffer[1] << 8));
    }

    public void WriteOutputs(ushort value)
    {
        WritePair(RegisterOlatA, value);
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
