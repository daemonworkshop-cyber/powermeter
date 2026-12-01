using PowerMeter.Hardware.Node;
using Xunit;

namespace PowerMeter.Tests;

public sealed class NodeProtocolTests
{
    [Fact]
    public void TryParse_ReadyCarriesDriverVersion()
    {
        const string line = """
            {"type":"ready","driver":"CS5490","driverVersion":"1.2.3","hardwareVersion":"2.2"}
            """;

        Assert.True(NodeMessage.TryParse(line, out var message, out var error));
        Assert.Null(error);
        Assert.Equal(NodeMessageType.Ready, message.Type);
        Assert.Equal("CS5490", message.Driver);
        Assert.Equal("1.2.3", message.DriverVersion);
        Assert.Equal("2.2", message.HardwareVersion);
    }

    [Fact]
    public void TryParse_DataBecomesMeasurementSample()
    {
        const string line = """
            {"type":"data","channelId":7,"ok":true,"v":230.2,"i":1.5,"p":340.1,"q":12.5,"pf":0.99,"f":50.01,"ts":"2026-11-29T10:15:30+00:00"}
            """;

        Assert.True(NodeMessage.TryParse(line, out var message, out _));
        var sample = message.ToSample();

        Assert.NotNull(sample);
        Assert.Equal(7, sample!.ChannelId);
        Assert.Equal(230.2, sample.Voltage, 3);
        Assert.Equal(1.5, sample.Current, 3);
        Assert.Equal(340.1, sample.ActivePower, 3);
        Assert.Equal(12.5, sample.ReactivePower, 3);
        Assert.Equal(0.99, sample.PowerFactor, 3);
        Assert.Equal(50.01, sample.Frequency, 3);
        Assert.Equal(2026, sample.Timestamp.Year);
    }

    [Fact]
    public void ToSample_ReturnsNullForFailedMeasurement()
    {
        const string line = """
            {"type":"data","channelId":2,"ok":false,"error":"Частота вне диапазона"}
            """;

        Assert.True(NodeMessage.TryParse(line, out var message, out _));
        Assert.Null(message.ToSample());
        Assert.Equal("Частота вне диапазона", message.Message);
    }

    [Fact]
    public void TryParse_ErrorKeepsChannelAndMessage()
    {
        const string line = """
            {"type":"error","channelId":3,"message":"Драйвер не открыт"}
            """;

        Assert.True(NodeMessage.TryParse(line, out var message, out _));
        Assert.Equal(NodeMessageType.Error, message.Type);
        Assert.Equal(3, message.ChannelId);
        Assert.Equal("Драйвер не открыт", message.Message);
    }

    [Fact]
    public void TryParse_InvalidJsonReturnsFalse()
    {
        Assert.False(NodeMessage.TryParse("{not-json", out _, out var error));
        Assert.NotNull(error);
    }

    [Fact]
    public void TryParse_EmptyLineReturnsFalse()
    {
        Assert.False(NodeMessage.TryParse("   ", out _, out var error));
        Assert.NotNull(error);
    }

    [Fact]
    public void TryParse_NonObjectJsonReturnsFalse()
    {
        Assert.False(NodeMessage.TryParse("[1,2,3]", out _, out var error));
        Assert.NotNull(error);
    }
}
