using PowerMeter.Core.Modbus;
using Xunit;

namespace PowerMeter.Tests;

public sealed class ModbusBitPackingTests
{
    [Fact]
    public void SetBit_PacksLinesIntoOneByte()
    {
        // Линии 0 и 2 — это 0b0000_0101: именно то, что раньше терялось,
        // когда буфер Modbus трактовался как массив bool.
        var buffer = new byte[2];

        ModbusBitPacking.SetBit(buffer, 0, true);
        ModbusBitPacking.SetBit(buffer, 2, true);

        Assert.Equal(0x05, buffer[0]);
        Assert.Equal(0x00, buffer[1]);
    }

    [Fact]
    public void SetBit_WritesLineAboveSevenIntoSecondByte()
    {
        var buffer = new byte[2];

        ModbusBitPacking.SetBit(buffer, 9, true);

        Assert.Equal(0x00, buffer[0]);
        Assert.Equal(0x02, buffer[1]);
    }

    [Fact]
    public void SetBit_FalseClearsOnlyTargetLine()
    {
        var buffer = new byte[] { 0xFF, 0xFF };

        ModbusBitPacking.SetBit(buffer, 2, false);

        Assert.Equal(0xFB, buffer[0]);
        Assert.Equal(0xFF, buffer[1]);
    }

    [Fact]
    public void GetBit_ReadsPackedLine()
    {
        var buffer = new byte[] { 0x05, 0x02 };

        Assert.True(ModbusBitPacking.GetBit(buffer, 0));
        Assert.False(ModbusBitPacking.GetBit(buffer, 1));
        Assert.True(ModbusBitPacking.GetBit(buffer, 2));
        Assert.True(ModbusBitPacking.GetBit(buffer, 9));
        Assert.False(ModbusBitPacking.GetBit(buffer, 8));
    }

    [Fact]
    public void SetBit_OutOfRange_IsIgnored()
    {
        var buffer = new byte[1];

        ModbusBitPacking.SetBit(buffer, 100, true);
        ModbusBitPacking.SetBit(buffer, -1, true);

        Assert.Equal(0x00, buffer[0]);
        Assert.False(ModbusBitPacking.GetBit(buffer, 100));
        Assert.False(ModbusBitPacking.GetBit(buffer, -1));
    }
}
