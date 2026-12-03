using Microsoft.Extensions.Logging.Abstractions;
using PowerMeter.Core.Abstractions;
using PowerMeter.Core.Models;
using PowerMeter.Hardware.I2c;
using Xunit;

namespace PowerMeter.Tests;

/// <summary>
/// Плата отвечает по шине и плата «на связи, но значения недостоверны» —
/// разные состояния. Раньше оба сводились к Online=false, и в интерфейсе
/// пропадала разница между «нет связи» и «датчик не подключён».
/// </summary>
public sealed class AdcServiceTests
{
    private static AdcService CreateService(FakeI2cBus bus, out I2cBusLock busLock)
    {
        busLock = new I2cBusLock();
        return new AdcService(bus, busLock, NullLogger<AdcService>.Instance);
    }

    private static AdcBoardConfig SingleBoard() => new()
    {
        Address = 0x68,
        Enabled = true,
        Sensor = AdcSensorKind.Thermistor,
        Resolution = 12
    };

    [Fact]
    public void Poll_WhenAllTransfersFail_ReportsNoConnection()
    {
        var bus = new FakeI2cBus { FailAll = true };
        var service = CreateService(bus, out var busLock);
        using (service)
        using (busLock)
        {
            service.ApplyConfiguration(new[] { SingleBoard() }, 0x68, 1, enabled: true);

            var snapshot = Assert.Single(service.Poll());

            Assert.False(snapshot.Online);
            Assert.False(snapshot.DataValid);
            Assert.All(snapshot.Channels, channel => Assert.True(channel.IoError));
        }
    }

    [Fact]
    public void Poll_WhenBoardRespondsButInputIsInvalid_StaysOnline()
    {
        // Шина отвечает нулями: значения недостоверны (нет сигнала),
        // но связь с платой есть.
        var bus = new FakeI2cBus();
        var service = CreateService(bus, out var busLock);
        using (service)
        using (busLock)
        {
            service.ApplyConfiguration(new[] { SingleBoard() }, 0x68, 1, enabled: true);

            var snapshot = Assert.Single(service.Poll());

            Assert.True(snapshot.Online);
            Assert.False(snapshot.DataValid);
            Assert.Contains(snapshot.Channels, channel => !channel.IoError && channel.Error is not null);
        }
    }

    [Fact]
    public void Poll_WhenDisabled_ReportsDisabled()
    {
        var bus = new FakeI2cBus();
        var service = CreateService(bus, out var busLock);
        using (service)
        using (busLock)
        {
            service.ApplyConfiguration(new[] { SingleBoard() }, 0x68, 1, enabled: false);

            var snapshot = Assert.Single(service.Poll());

            Assert.False(snapshot.Online);
            Assert.False(snapshot.DataValid);
        }
    }
}
