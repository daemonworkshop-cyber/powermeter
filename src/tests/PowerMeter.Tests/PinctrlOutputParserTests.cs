using PowerMeter.Core.Diagnostics;
using Xunit;

namespace PowerMeter.Tests;

public sealed class PinctrlOutputParserTests
{
    [Fact]
    public void Parse_ReadsLevelModeAndComment()
    {
        var pins = PinctrlOutputParser.Parse("17: op -- -- | lo // GPIO17 = output");

        var pin = Assert.Single(pins);
        Assert.Equal(17, pin.Bcm);
        Assert.Equal("op", pin.Function);
        Assert.Equal("lo", pin.Level);
        Assert.True(pin.IsLow);
        Assert.False(pin.IsHigh);
        Assert.Equal("GPIO17 = output", pin.Comment);
        Assert.Equal("выход", pin.ModeText);
    }

    [Fact]
    public void Parse_HandlesAlternativeFunctionWithSingleFlag()
    {
        var pins = PinctrlOutputParser.Parse(" 2: a0    -- | hi // GPIO2 = SDA1");

        var pin = Assert.Single(pins);
        Assert.Equal(2, pin.Bcm);
        Assert.Equal("a0", pin.Function);
        Assert.Equal("ALT0", pin.ModeText);
        Assert.Equal("hi", pin.Level);
        Assert.True(pin.IsHigh);
        Assert.Equal("GPIO2 = SDA1", pin.Comment);
    }

    [Fact]
    public void Parse_ReadsPullAndDriveFlags()
    {
        var pins = PinctrlOutputParser.Parse(" 3: ip    pu | lo // GPIO3 = SCL1");

        var pin = Assert.Single(pins);
        Assert.Equal("pu", pin.Pull);
        Assert.Equal("—", pin.Drive);
    }

    [Fact]
    public void Parse_KeepsLineWithoutComment()
    {
        var pins = PinctrlOutputParser.Parse("24: op -- -- | hi");

        var pin = Assert.Single(pins);
        Assert.Equal(24, pin.Bcm);
        Assert.Equal("hi", pin.Level);
        Assert.Equal(string.Empty, pin.Comment);
    }

    [Fact]
    public void Parse_SupportsRaspiGpioOutput()
    {
        var pins = PinctrlOutputParser.Parse("GPIO 17: level=1 fsel=1 func=OUTPUT");

        var pin = Assert.Single(pins);
        Assert.Equal(17, pin.Bcm);
        Assert.Equal("op", pin.Function);
        Assert.Equal("hi", pin.Level);
        Assert.Equal("выход", pin.ModeText);
    }

    [Fact]
    public void Parse_SkipsUnrelatedLines()
    {
        const string output =
            "BANK0 (GPIO 0 to 27):\n" +
            "17: op -- -- | lo // GPIO17 = output\n" +
            "some garbage line\n";

        var pins = PinctrlOutputParser.Parse(output);

        Assert.Single(pins);
        Assert.Equal(17, pins[0].Bcm);
    }

    [Theory]
    [InlineData("")]
    [InlineData(null)]
    [InlineData("   \n  \n")]
    public void Parse_ReturnsEmptyForBlankInput(string? output)
    {
        Assert.Empty(PinctrlOutputParser.Parse(output));
    }

    [Fact]
    public void Parse_ReadsAllLinesWithCrLf()
    {
        const string output = "2: a0 -- | hi // SDA\r\n3: a0 -- | hi // SCL\r\n";
        var pins = PinctrlOutputParser.Parse(output);

        Assert.Equal(2, pins.Count);
        Assert.Equal(2, pins[0].Bcm);
        Assert.Equal(3, pins[1].Bcm);
    }
}
