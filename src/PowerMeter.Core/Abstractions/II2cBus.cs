namespace PowerMeter.Core.Abstractions;

/// <summary>
/// Абстракция шины I2C: позволяет подменить железо в тестах.
/// </summary>
public interface II2cBus
{
    /// <summary>Записывает байты в устройство с указанным адресом.</summary>
    void Write(int address, byte[] data);

    /// <summary>Пишет указатель регистра и читает ответ.</summary>
    byte[] WriteRead(int address, byte[] write, int readLength);

    /// <summary>Проверяет, отвечает ли устройство на адресе.</summary>
    bool Probe(int address);
}
