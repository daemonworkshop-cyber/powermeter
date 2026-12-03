using Microsoft.Extensions.Logging.Abstractions;
using PowerMeter.Core.Models;
using PowerMeter.Hardware.I2c;
using Xunit;

namespace PowerMeter.Tests;

public sealed class Mpc23017ChipTests
{
    [Fact]
    public void Initialize_WritesInvertedDirectionMaskAndRestoresOutputs()
    {
        var bus = new FakeI2cBus();
        var chip = new Mpc23017Chip(bus, 0x20);

        chip.Initialize(new ChipConfig
        {
            Address = 0x20,
            DirectionMask = 0x000F,
            InvertMask = 0x0010,
            OutputState = 0x0005
        });

        Assert.Equal(0xF0, bus.GetRegister(0x20, Mpc23017Chip.RegisterIodirA));
        Assert.Equal(0xFF, bus.GetRegister(0x20, Mpc23017Chip.RegisterIodirB));
        // Подтяжки к плюсу выключены: входы держит сама плата, иначе оба
        // состояния читались бы как 1. Регистр сбрасывается явно.
        Assert.Equal(0x00, bus.GetRegister(0x20, Mpc23017Chip.RegisterGppuA));
        Assert.Equal(0x00, bus.GetRegister(0x20, Mpc23017Chip.RegisterGppuB));
        Assert.Equal(0x10, bus.GetRegister(0x20, Mpc23017Chip.RegisterIpolA));
        Assert.Equal(0x00, bus.GetRegister(0x20, Mpc23017Chip.RegisterIpolB));
        Assert.Equal(0x05, bus.GetRegister(0x20, Mpc23017Chip.RegisterOlatA));
        Assert.Equal(0x00, bus.GetRegister(0x20, Mpc23017Chip.RegisterOlatB));
    }

    [Fact]
    public void ReadInputs_CombinesPortAAndPortB()
    {
        var bus = new FakeI2cBus();
        bus.SetRegister(0x21, Mpc23017Chip.RegisterGpioA, 0x34);
        bus.SetRegister(0x21, Mpc23017Chip.RegisterGpioB, 0x12);

        var chip = new Mpc23017Chip(bus, 0x21);

        Assert.Equal(0x1234, chip.ReadInputs());
    }

    [Fact]
    public void WriteOutputs_WritesBothPorts()
    {
        var bus = new FakeI2cBus();
        var chip = new Mpc23017Chip(bus, 0x22);

        chip.WriteOutputs(0xA55A);

        Assert.Equal(0x5A, bus.GetRegister(0x22, Mpc23017Chip.RegisterOlatA));
        Assert.Equal(0xA5, bus.GetRegister(0x22, Mpc23017Chip.RegisterOlatB));
    }

    [Fact]
    public void Initialize_OutputInvert_WritesInvertedLatchOnStartup()
    {
        var bus = new FakeI2cBus();
        var chip = new Mpc23017Chip(bus, 0x20);

        // Плата реле с активным низким уровнем: логически все выходы выключены,
        // поэтому физически в защёлку должны попасть единицы, иначе реле замкнутся.
        chip.Initialize(new ChipConfig
        {
            Address = 0x20,
            DirectionMask = 0x000F,
            OutputInvertMask = 0x000F,
            OutputState = 0x0000
        });

        Assert.Equal(0x0F, bus.GetRegister(0x20, Mpc23017Chip.RegisterOlatA));
    }

    [Fact]
    public void WriteOutputs_AppliesInvertMaskToOutputLinesOnly()
    {
        var bus = new FakeI2cBus();
        var chip = new Mpc23017Chip(bus, 0x22);

        // Маска инверсии ограничена выходными линиями: входные биты не инвертируются.
        chip.WriteOutputs(0x0001, outputInvertMask: 0x0003);

        Assert.Equal(0x02, bus.GetRegister(0x22, Mpc23017Chip.RegisterOlatA));
        Assert.Equal(0x00, bus.GetRegister(0x22, Mpc23017Chip.RegisterOlatB));
    }

    [Fact]
    public void EffectiveOutputInvertMask_IgnoresInputLines()
    {
        var chip = new ChipConfig
        {
            Address = 0x20,
            DirectionMask = 0x000F,
            OutputInvertMask = 0xFFFF
        };

        Assert.Equal(0x000F, chip.EffectiveOutputInvertMask);
        Assert.Equal(0x000F, chip.ToPhysicalOutputs(0x0000));
    }

    [Fact]
    public void EffectiveDirectionMask_InputModeForcesAllLinesToInputs()
    {
        var chip = new ChipConfig
        {
            Address = 0x20,
            Mode = GpioChipMode.Input,
            DirectionMask = 0x00FF
        };

        Assert.Equal(0, chip.EffectiveDirectionMask);
        // Сохранённая маска не теряется: при возврате в режим управления она снова в силе.
        Assert.Equal(0x00FF, chip.DirectionMask);

        chip.Mode = GpioChipMode.Output;
        Assert.Equal(0x00FF, chip.EffectiveDirectionMask);
    }

    [Fact]
    public void Initialize_InputMode_SetsAllLinesAsInputs()
    {
        var bus = new FakeI2cBus();
        var chip = new Mpc23017Chip(bus, 0x20);

        chip.Initialize(new ChipConfig
        {
            Address = 0x20,
            Mode = GpioChipMode.Input,
            DirectionMask = 0x000F,
            OutputState = 0x0005
        });

        Assert.Equal(0xFF, bus.GetRegister(0x20, Mpc23017Chip.RegisterIodirA));
        Assert.Equal(0xFF, bus.GetRegister(0x20, Mpc23017Chip.RegisterIodirB));
        Assert.Equal(0x00, bus.GetRegister(0x20, Mpc23017Chip.RegisterOlatA));
    }
}

public sealed class BoardServiceTests
{
    private static BoardService CreateService(FakeI2cBus bus, ChipConfig config)
    {
        var service = new BoardService(bus, NullLogger<BoardService>.Instance);
        service.ApplyConfiguration(new[] { config }, config.Address, 1, enabled: true);
        return service;
    }

    [Fact]
    public void Poll_ReportsOnlineChipAndRestoresOutputState()
    {
        var bus = new FakeI2cBus();
        bus.SetRegister(0x20, Mpc23017Chip.RegisterGpioA, 0x0A);

        using var service = CreateService(bus, new ChipConfig
        {
            Address = 0x20,
            DirectionMask = 0x0003,
            OutputState = 0x0001
        });

        var snapshot = Assert.Single(service.Poll());

        Assert.True(snapshot.Online);
        Assert.Equal(0x0A, snapshot.Inputs);
        Assert.Equal(0x01, snapshot.Outputs);
        Assert.Equal(0x01, bus.GetRegister(0x20, Mpc23017Chip.RegisterOlatA));
    }

    [Fact]
    public void SetCoil_TogglesOutputAndRejectsInputLines()
    {
        var bus = new FakeI2cBus();

        using var service = CreateService(bus, new ChipConfig
        {
            Address = 0x20,
            DirectionMask = 0x0001,
            OutputState = 0x0000
        });

        service.Poll();

        Assert.True(service.SetCoil(0, 0, true));
        Assert.Equal(0x01, bus.GetRegister(0x20, Mpc23017Chip.RegisterOlatA));

        Assert.True(service.SetCoil(0, 0, false));
        Assert.Equal(0x00, bus.GetRegister(0x20, Mpc23017Chip.RegisterOlatA));

        Assert.False(service.SetCoil(0, 1, true));
    }

    [Fact]
    public void SetCoil_ActiveLowBoard_WritesZeroToEnergiseRelay()
    {
        var bus = new FakeI2cBus();

        using var service = CreateService(bus, new ChipConfig
        {
            Address = 0x20,
            DirectionMask = 0x0001,
            OutputInvertMask = 0x0001,
            OutputState = 0x0000
        });

        service.Poll();
        // После старта реле выключено: на линии высокий уровень.
        Assert.Equal(0x01, bus.GetRegister(0x20, Mpc23017Chip.RegisterOlatA));

        Assert.True(service.SetCoil(0, 0, true));
        Assert.Equal(0x00, bus.GetRegister(0x20, Mpc23017Chip.RegisterOlatA));

        // В API и снимке состояние остаётся логическим: «реле включено».
        Assert.Equal(0x01, service.GetOutputState(0));
    }

    [Fact]
    public void Poll_MarksChipOfflineWhenBusFails()
    {
        var bus = new FakeI2cBus();
        using var service = CreateService(bus, new ChipConfig { Address = 0x20, Enabled = true });

        bus.FailAll = true;

        var snapshot = Assert.Single(service.Poll());
        Assert.False(snapshot.Online);
        Assert.NotNull(snapshot.LastError);
    }

    [Fact]
    public void Poll_SkipsDisabledChip()
    {
        var bus = new FakeI2cBus();
        using var service = CreateService(bus, new ChipConfig { Address = 0x20, Enabled = false });

        var snapshot = Assert.Single(service.Poll());
        Assert.False(snapshot.Online);
        Assert.Equal("Отключён в настройках", snapshot.LastError);
    }

    [Fact]
    public void Poll_SuppressesSingleSampleGlitch()
    {
        var bus = new FakeI2cBus();
        bus.SetRegister(0x20, Mpc23017Chip.RegisterGpioA, 0x00);

        using var service = new BoardService(bus, NullLogger<BoardService>.Instance);
        service.ApplyConfiguration(
            new[] { new ChipConfig { Address = 0x20, Enabled = true } },
            0x20,
            1,
            enabled: true,
            debounceSamples: 2,
            debounceMs: 0);

        Assert.Equal(0x00, Assert.Single(service.Poll()).Inputs);

        // Одиночный выброс на линии 2 не должен попасть в опубликованное состояние.
        bus.SetRegister(0x20, Mpc23017Chip.RegisterGpioA, 0x04);
        Assert.Equal(0x00, Assert.Single(service.Poll()).Inputs);

        bus.SetRegister(0x20, Mpc23017Chip.RegisterGpioA, 0x00);
        Assert.Equal(0x00, Assert.Single(service.Poll()).Inputs);
    }

    [Fact]
    public void Poll_AcceptsStableChangeAfterConfirmingSamples()
    {
        var bus = new FakeI2cBus();
        bus.SetRegister(0x20, Mpc23017Chip.RegisterGpioA, 0x00);

        using var service = new BoardService(bus, NullLogger<BoardService>.Instance);
        service.ApplyConfiguration(
            new[] { new ChipConfig { Address = 0x20, Enabled = true } },
            0x20,
            1,
            enabled: true,
            debounceSamples: 2,
            debounceMs: 0);

        service.Poll();
        bus.SetRegister(0x20, Mpc23017Chip.RegisterGpioA, 0x04);

        Assert.Equal(0x00, Assert.Single(service.Poll()).Inputs);
        Assert.Equal(0x04, Assert.Single(service.Poll()).Inputs);
    }

    [Fact]
    public void ReadInputs_RejectsShortGlitchSeenBySingleSample()
    {
        var bus = new FakeI2cBus();
        var chip = new Mpc23017Chip(bus, 0x20);

        // Наводка попала только в первый отсчёт из трёх — большинство её отбрасывает.
        bus.GpioReadSequence = new Queue<(byte, byte)>(new[]
        {
            ((byte)0xFF, (byte)0xFF),
            ((byte)0x05, (byte)0x00),
            ((byte)0x05, (byte)0x00)
        });

        Assert.Equal(0x0005, chip.ReadInputs(samples: 3, gapMs: 0));
    }

    [Fact]
    public void ReadInputs_AcceptsStateConfirmedByMajority()
    {
        var bus = new FakeI2cBus();
        var chip = new Mpc23017Chip(bus, 0x20);

        bus.GpioReadSequence = new Queue<(byte, byte)>(new[]
        {
            ((byte)0x0A, (byte)0x00),
            ((byte)0x0A, (byte)0x00),
            ((byte)0x0A, (byte)0x00)
        });

        Assert.Equal(0x000A, chip.ReadInputs(samples: 3, gapMs: 0));
    }

    [Fact]
    public void ReadInputs_SingleSampleReturnsRawValue()
    {
        var bus = new FakeI2cBus();
        var chip = new Mpc23017Chip(bus, 0x20);

        // Без подтверждения видно «сырое» значение — так проверяется сам датчик.
        bus.GpioReadSequence = new Queue<(byte, byte)>(new[] { ((byte)0xFF, (byte)0xFF) });

        Assert.Equal(0xFFFF, chip.ReadInputs(samples: 1, gapMs: 0));
    }

    [Fact]
    public void Poll_RejectsNoiseInsideConfirmationWindow()
    {
        var bus = new FakeI2cBus();
        bus.SetRegister(0x20, Mpc23017Chip.RegisterGpioA, 0x05);

        using var service = new BoardService(bus, NullLogger<BoardService>.Instance);
        service.ApplyConfiguration(
            new[] { new ChipConfig { Address = 0x20, Enabled = true } },
            0x20,
            1,
            enabled: true,
            debounceSamples: 1,
            debounceMs: 0);

        Assert.Equal(0x05, Assert.Single(service.Poll()).Inputs);

        // Помеха занимает 4 отсчёта из 9 — большинство по каждому биту остаётся верным.
        bus.GpioReadSequence = new Queue<(byte, byte)>(new[]
        {
            ((byte)0x05, (byte)0x00),
            ((byte)0xFF, (byte)0xFF),
            ((byte)0xFF, (byte)0xFF),
            ((byte)0x05, (byte)0x00),
            ((byte)0xFF, (byte)0xFF),
            ((byte)0x05, (byte)0x00),
            ((byte)0xFF, (byte)0xFF),
            ((byte)0x05, (byte)0x00),
            ((byte)0x05, (byte)0x00)
        });

        var snapshot = Assert.Single(service.Poll());
        Assert.True(snapshot.Online);
        Assert.Equal(0x05, snapshot.Inputs);
    }

    [Fact]
    public void TryMapCoil_PacksSixteenLinesPerChip()
    {
        Assert.True(BoardService.TryMapCoil(17, out var chipIndex, out var pin));
        Assert.Equal(1, chipIndex);
        Assert.Equal(1, pin);
        Assert.Equal(17, BoardService.ToCoilIndex(1, 1));
    }

    [Fact]
    public void InputOnlyChip_RejectsOutputWritesAndReportsMode()
    {
        var bus = new FakeI2cBus();

        using var service = CreateService(bus, new ChipConfig
        {
            Address = 0x20,
            Mode = GpioChipMode.Input,
            DirectionMask = 0x0001,
            OutputState = 0x0000
        });

        var snapshot = Assert.Single(service.Poll());
        Assert.Equal(GpioChipMode.Input, snapshot.Mode);

        // Режим «только чтение»: линия 0 сохранена как выход в маске, но запись запрещена.
        Assert.False(service.IsOutputLine(0x20, 0));
        Assert.False(service.SetCoil(0, 0, true));
        Assert.Equal(0x00, bus.GetRegister(0x20, Mpc23017Chip.RegisterOlatA));
    }

    [Fact]
    public void OutputMode_KeepsDirectionMaskActive()
    {
        var bus = new FakeI2cBus();

        using var service = CreateService(bus, new ChipConfig
        {
            Address = 0x20,
            Mode = GpioChipMode.Output,
            DirectionMask = 0x0001
        });

        service.Poll();

        Assert.True(service.IsOutputLine(0x20, 0));
        Assert.True(service.SetCoil(0, 0, true));
    }
}
