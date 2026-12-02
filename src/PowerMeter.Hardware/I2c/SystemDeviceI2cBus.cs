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

    /// <summary>Номер используемой шины (/dev/i2c-N).</summary>
    public int BusId => _busId;

    /// <summary>
    /// Шины, которые реально есть в системе (/dev/i2c-N). На машинах без Linux-шины
    /// метод возвращает пустой список — вызывающий код решает, что делать дальше.
    /// </summary>
    public static IReadOnlyList<int> ListBuses()
    {
        var result = new List<int>();

        try
        {
            if (!Directory.Exists("/dev"))
                return result;

            foreach (var path in Directory.EnumerateFiles("/dev", "i2c-*"))
            {
                var name = Path.GetFileName(path);
                if (!name.StartsWith("i2c-", StringComparison.Ordinal))
                    continue;

                if (int.TryParse(name.AsSpan(4), out var id) && id is >= 0 and <= 20)
                    result.Add(id);
            }
        }
        catch
        {
            // Нет доступа к /dev или шина не поддерживается платформой.
        }

        result.Sort();
        return result;
    }

    /// <summary>
    /// Ищет шину, на которой отвечает устройство по адресу <paramref name="address"/>.
    /// Возвращает <c>null</c>, если ни одна шина не ответила.
    /// </summary>
    public static int? FindBus(int address, IReadOnlyList<int>? buses = null)
    {
        foreach (var busId in buses ?? ListBuses())
        {
            using var bus = new SystemDeviceI2cBus(busId);
            if (bus.Probe(address))
                return busId;
        }

        return null;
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
