using PowerMeter.Hardware.I2c;
using Xunit;

namespace PowerMeter.Tests;

public sealed class I2cBusDiscoveryTests
{
    [Fact]
    public void FindBus_OnEmptyList_ReturnsNull()
    {
        var result = SystemDeviceI2cBus.FindBus(0x20, Array.Empty<int>());

        Assert.Null(result);
    }

    [Fact]
    public void FindBus_WithUnavailableBus_ReturnsNull()
    {
        // Шина 199 не может существовать: ListBuses отбрасывает всё выше 20.
        var result = SystemDeviceI2cBus.FindBus(0x20, new[] { 199 });

        Assert.Null(result);
    }

    [Fact]
    public void ListBuses_ReturnsOnlyPlausibleIds()
    {
        var buses = SystemDeviceI2cBus.ListBuses();

        Assert.All(buses, id => Assert.InRange(id, 0, 20));
        Assert.Equal(buses.OrderBy(id => id), buses);
        Assert.Equal(buses.Distinct(), buses);
    }
}
