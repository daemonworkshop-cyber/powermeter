using PowerMeter.Core.Models;
using Xunit;

namespace PowerMeter.Tests;

public sealed class MeterSettingsTests
{
    [Fact]
    public void Normalize_ClampsInvalidValues()
    {
        var settings = new MeterSettings
        {
            ChipCount = 100,
            FirstBoardAddress = 0x20,
            I2cBusId = 99,
            BoardPollIntervalMs = 1,
            MeasurementIntervalMs = -5,
            ModbusPort = 0,
            ModbusUnitId = 0,
            SampleTime = 1000,
            VoltageScale = -1,
            DatabasePath = " "
        };

        var normalized = settings.Normalize();

        Assert.InRange(normalized.ChipCount, 1, 8);
        Assert.InRange(normalized.FirstBoardAddress + normalized.ChipCount, 0x08, 0x78);
        Assert.Equal(8, normalized.I2cBusId);
        Assert.Equal(50, normalized.BoardPollIntervalMs);
        Assert.Equal(0, normalized.MeasurementIntervalMs);
        Assert.Equal(1, normalized.ModbusPort);
        Assert.Equal(1, normalized.ModbusUnitId);
        Assert.Equal(300, normalized.SampleTime);
        Assert.Equal(354, normalized.VoltageScale);
        Assert.Equal("powermeter.db", normalized.DatabasePath);
    }

    [Fact]
    public void Normalize_ShrinksChipCountWhenRangeExceedsAddressSpace()
    {
        var settings = new MeterSettings
        {
            FirstBoardAddress = 0x74,
            ChipCount = 8
        };

        var normalized = settings.Normalize();

        Assert.Equal(0x74, normalized.FirstBoardAddress);
        Assert.Equal(4, normalized.ChipCount);
    }

    [Theory]
    [InlineData(null, DriverNames.Cs5490)]
    [InlineData("", DriverNames.Cs5490)]
    [InlineData("  ", DriverNames.Cs5490)]
    [InlineData("CS5490", DriverNames.Cs5490)]
    [InlineData("cs5490", DriverNames.Cs5490)]
    [InlineData("cs5463", DriverNames.Cs5463)]
    [InlineData("CS5463", DriverNames.Cs5463)]
    [InlineData("auto", DriverNames.Auto)]
    [InlineData("AUTO", DriverNames.Auto)]
    [InlineData("что-то", DriverNames.Cs5490)]
    public void Driver_IsNormalized(string? value, string expected)
    {
        var settings = new MeterSettings { Driver = value! };

        Assert.Equal(expected, settings.Normalize().Driver);
    }

    [Fact]
    public void Driver_DefaultsToCs5490()
    {
        Assert.Equal(DriverNames.Cs5490, new MeterSettings().Driver);
    }
}
