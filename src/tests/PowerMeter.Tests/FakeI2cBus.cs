using PowerMeter.Core.Abstractions;

namespace PowerMeter.Tests;

/// <summary>Виртуальная шина I2C с регистровой моделью MCP23017.</summary>
internal sealed class FakeI2cBus : II2cBus
{
    private readonly Dictionary<int, Dictionary<byte, byte>> _registers = new();

    public bool FailAll { get; set; }

    /// <summary>
    /// Если задано, <see cref="Probe"/> отвечает только для этих адресов.
    /// Нужно для проверки сканирования: на шине есть не все адреса диапазона.
    /// </summary>
    public HashSet<int>? RespondingAddresses { get; set; }

    /// <summary>
    /// Очередь подменённых значений портов A/B для регистра GPIO (0x12).
    /// Позволяет смоделировать импульс наводки: чтения берут значения по порядку.
    /// </summary>
    public Queue<(byte A, byte B)>? GpioReadSequence { get; set; }

    public void Write(int address, byte[] data)
    {
        EnsureAvailable(address);
        if (data.Length == 0)
            return;

        var registers = GetOrCreate(address);
        for (var index = 1; index < data.Length; index++)
            registers[(byte)(data[0] + index - 1)] = data[index];
    }

    public byte[] WriteRead(int address, byte[] write, int readLength)
    {
        EnsureAvailable(address);
        var registers = GetOrCreate(address);
        var start = write.Length > 0 ? write[0] : (byte)0;
        var result = new byte[readLength];

        // Смоделированный импульс наводки: отдаём заранее заданную пару A/B.
        if (readLength == 2 && start == 0x12 && GpioReadSequence is { Count: > 0 })
        {
            var (a, b) = GpioReadSequence.Dequeue();
            result[0] = a;
            result[1] = b;
            return result;
        }

        for (var index = 0; index < readLength; index++)
        {
            var register = (byte)(start + index);
            result[index] = registers.TryGetValue(register, out var value) ? value : (byte)0;
        }

        return result;
    }

    public bool Probe(int address)
    {
        if (FailAll)
            return false;

        if (RespondingAddresses is { } responding)
            return responding.Contains(address);

        // Чип «отвечает», если для него уже есть регистры или шина доступна.
        return true;
    }

    public byte GetRegister(int address, byte register) =>
        GetOrCreate(address).TryGetValue(register, out var value) ? value : (byte)0;

    public void SetRegister(int address, byte register, byte value) =>
        GetOrCreate(address)[register] = value;

    private Dictionary<byte, byte> GetOrCreate(int address)
    {
        if (!_registers.TryGetValue(address, out var registers))
        {
            registers = new Dictionary<byte, byte>();
            _registers[address] = registers;
        }

        return registers;
    }

    private void EnsureAvailable(int address)
    {
        if (FailAll)
            throw new IOException($"Устройство 0x{address:X2} не отвечает");
    }
}
