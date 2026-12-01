using System.Device.I2c;
using PowerMeter.Core.Abstractions;

namespace PowerMeter.Hardware.I2c;

/// <summary>
/// Шина I2C поверх System.Device.I2c (Linux /dev/i2c-N на Raspberry Pi).
/// </summary>
public sealed class SystemDeviceI2cBus : II2cBus, IDisposable
{
    private readonly int _busId;
    private readonly Dictionary<int, I2cDevice> _devices = new();
    private readonly object _gate = new();
    private bool _disposed;

    public SystemDeviceI2cBus(int busId = 1)
    {
        _busId = busId;
    }

    public void Write(int address, byte[] data)
    {
        GetDevice(address).Write(data);
    }

    public byte[] WriteRead(int address, byte[] write, int readLength)
    {
        var buffer = new byte[readLength];
        GetDevice(address).WriteRead(write, buffer);
        return buffer;
    }

    public bool Probe(int address)
    {
        try
        {
            WriteRead(address, new byte[] { 0x00 }, 1);
            return true;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>Сбрасывает открытые устройства, чтобы следующая операция пересоздала их.</summary>
    public void ResetDevice(int address)
    {
        lock (_gate)
        {
            if (_devices.Remove(address, out var device))
                device.Dispose();
        }
    }

    private I2cDevice GetDevice(int address)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        lock (_gate)
        {
            if (_devices.TryGetValue(address, out var existing))
                return existing;

            var device = I2cDevice.Create(new I2cConnectionSettings(_busId, address));
            _devices[address] = device;
            return device;
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed)
                return;
            _disposed = true;

            foreach (var device in _devices.Values)
                device.Dispose();
            _devices.Clear();
        }
    }
}
