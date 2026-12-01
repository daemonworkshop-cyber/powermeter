namespace PowerMeter.Core.Modbus;

/// <summary>
/// Упаковка линий Modbus в байтовые буферы coils / discrete inputs.
/// Линия 0 — младший бит первого байта (LSB-first), как требует спецификация Modbus.
/// </summary>
public static class ModbusBitPacking
{
    /// <summary>Читает состояние линии из байтового буфера.</summary>
    public static bool GetBit(ReadOnlySpan<byte> buffer, int index)
    {
        if (index < 0)
            return false;

        var byteIndex = index >> 3;
        return byteIndex < buffer.Length &&
               (buffer[byteIndex] & (1 << (index & 7))) != 0;
    }

    /// <summary>Пишет состояние линии в байтовый буфер, не затрагивая соседние линии.</summary>
    public static void SetBit(Span<byte> buffer, int index, bool value)
    {
        if (index < 0)
            return;

        var byteIndex = index >> 3;
        if (byteIndex >= buffer.Length)
            return;

        var mask = (byte)(1 << (index & 7));
        if (value)
            buffer[byteIndex] |= mask;
        else
            buffer[byteIndex] &= (byte)~mask;
    }
}
