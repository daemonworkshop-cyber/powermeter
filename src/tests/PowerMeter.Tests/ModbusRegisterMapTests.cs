using PowerMeter.Core.Modbus;
using PowerMeter.Core.Models;
using Xunit;

namespace PowerMeter.Tests;

public sealed class ModbusRegisterMapTests
{
    [Fact]
    public void EncodeChannel_ScalesValuesAndPacksSignedFields()
    {
        var sample = new MeasurementSample(
            ChannelId: 1,
            Voltage: 230.14,
            Current: 1.26,
            ActivePower: -100.54,
            ReactivePower: 12.34,
            PowerFactor: -0.951,
            Frequency: 50.02,
            Timestamp: DateTimeOffset.UtcNow);

        var registers = ModbusRegisterMap.EncodeChannel(sample);

        Assert.Equal(8, registers.Length);
        Assert.Equal(2301, registers[0]);
        Assert.Equal(13, registers[1]);
        Assert.Equal(unchecked((ushort)-1005), registers[2]);
        Assert.Equal(123, registers[3]);
        Assert.Equal(unchecked((ushort)-951), registers[4]);
        Assert.Equal(5002, registers[5]);
        Assert.Equal(ModbusRegisterMap.StatusValid, registers[6]);
        Assert.Equal(0, registers[7]);
    }

    [Fact]
    public void EncodeChannel_AddsStaleFlag()
    {
        var sample = new MeasurementSample(2, 230, 1, 230, 0, 1, 50, DateTimeOffset.UtcNow);
        var registers = ModbusRegisterMap.EncodeChannel(sample, stale: true);

        Assert.Equal((ushort)(ModbusRegisterMap.StatusValid | ModbusRegisterMap.StatusStale), registers[6]);
    }

    [Fact]
    public void EncodeChannel_WithoutSampleMarksNoData()
    {
        var registers = ModbusRegisterMap.EncodeChannel(null);

        Assert.Equal(ModbusRegisterMap.StatusNoData, registers[6]);
        Assert.All(registers.Take(6), value => Assert.Equal(0, value));
    }

    [Fact]
    public void EncodeChannel_ClampsOverflow()
    {
        var sample = new MeasurementSample(
            3, 70_000, 10_000, 400_000, -400_000, 100.0, 1000, DateTimeOffset.UtcNow);

        var registers = ModbusRegisterMap.EncodeChannel(sample);

        Assert.Equal(ushort.MaxValue, registers[0]);
        Assert.Equal(ushort.MaxValue, registers[1]);
        Assert.Equal(unchecked((ushort)short.MaxValue), registers[2]);
        Assert.Equal(unchecked((ushort)short.MinValue), registers[3]);
        Assert.Equal(unchecked((ushort)short.MaxValue), registers[4]);
        Assert.Equal(ushort.MaxValue, registers[5]);
    }

    [Theory]
    [InlineData(0, 0x0100)]
    [InlineData(1, 0x0108)]
    [InlineData(127, 0x04F8)]
    public void ChannelAddress_PlacesBlocksOfEightRegisters(int channelIndex, int expected)
    {
        Assert.Equal(expected, ModbusRegisterMap.ChannelAddress(channelIndex));
    }

    [Fact]
    public void ChannelAddress_RejectsOutOfRange()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => ModbusRegisterMap.ChannelAddress(128));
        Assert.Throws<ArgumentOutOfRangeException>(() => ModbusRegisterMap.ChannelAddress(-1));
    }

    [Theory]
    [InlineData(0, 0x0020, 0x0030, 0x0040)]
    [InlineData(1, 0x0021, 0x0031, 0x0041)]
    [InlineData(7, 0x0027, 0x0037, 0x0047)]
    public void ChipWordAddress_PlacesOneRegisterPerChip(int chipIndex, int inputs, int outputs, int status)
    {
        Assert.Equal(inputs, ModbusRegisterMap.InputWordAddress(chipIndex));
        Assert.Equal(outputs, ModbusRegisterMap.OutputWordAddress(chipIndex));
        Assert.Equal(status, ModbusRegisterMap.ChipStatusAddress(chipIndex));
    }

    [Fact]
    public void ChipWordAddress_RejectsOutOfRange()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => ModbusRegisterMap.InputWordAddress(8));
        Assert.Throws<ArgumentOutOfRangeException>(() => ModbusRegisterMap.OutputWordAddress(-1));
        Assert.Throws<ArgumentOutOfRangeException>(() => ModbusRegisterMap.ChipStatusAddress(8));
    }

    [Theory]
    [InlineData(false, false, 0)]
    [InlineData(true, false, 1)]
    [InlineData(false, true, 2)]
    [InlineData(true, true, 3)]
    public void EncodeChipStatus_PacksEnabledAndOnline(bool enabled, bool online, int expected)
    {
        Assert.Equal((ushort)expected, ModbusRegisterMap.EncodeChipStatus(enabled, online));
    }
}
