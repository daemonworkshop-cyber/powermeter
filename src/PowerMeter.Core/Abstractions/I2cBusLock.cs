namespace PowerMeter.Core.Abstractions;

/// <summary>
/// Общий семафор шины I2C. Шина не допускает параллельных транзакций,
/// поэтому платы реле (MCP23017) и платы АЦП (MCP3424) опрашиваются
/// строго по очереди через один и тот же объект.
/// </summary>
public sealed class I2cBusLock : IDisposable
{
    private readonly SemaphoreSlim _semaphore = new(1, 1);
    private bool _disposed;

    public bool Wait(int millisecondsTimeout) =>
        !_disposed && _semaphore.Wait(millisecondsTimeout);

    public void Release()
    {
        if (!_disposed)
            _semaphore.Release();
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        _semaphore.Dispose();
    }
}
