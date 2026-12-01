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
    public void TryMapCoil_PacksSixteenLinesPerChip()
    {
        Assert.True(BoardService.TryMapCoil(17, out var chipIndex, out var pin));
        Assert.Equal(1, chipIndex);
        Assert.Equal(1, pin);
        Assert.Equal(17, BoardService.ToCoilIndex(1, 1));
    }
}
