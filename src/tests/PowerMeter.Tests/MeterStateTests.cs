using PowerMeter.Core.Models;
using PowerMeter.Core.State;
using Xunit;

namespace PowerMeter.Tests;

public sealed class MeterStateTests
{
    [Fact]
    public void Uptime_StartsSmallAndGrows()
    {
        var state = new MeterState();

        var first = state.Uptime;

        Assert.True(first >= TimeSpan.Zero);
        Assert.True(first < TimeSpan.FromSeconds(5));

        Thread.Sleep(60);

        Assert.True(state.Uptime > first, "аптайм должен расти");
    }

    [Fact]
    public void StartedAt_IsConsistentWithUptime()
    {
        var state = new MeterState();

        var expected = DateTimeOffset.UtcNow - state.Uptime;

        Assert.True(
            Math.Abs((state.StartedAt - expected).TotalSeconds) < 1,
            "время старта должно быть согласовано с аптаймом");
    }

    [Fact]
    public void Probe_IsNullUntilFirstRead()
    {
        var state = new MeterState();

        Assert.Null(state.GetProbe());
    }

    [Fact]
    public void BeginProbe_ReportsReadingChannel()
    {
        var state = new MeterState();
        var channel = new ChannelConfig { Id = 7, Name = "QF7", Board = 2, CurrentChannel = 5 };

        state.BeginProbe(channel);
        var probe = state.GetProbe();

        Assert.NotNull(probe);
        Assert.Equal(7, probe!.ChannelId);
        Assert.Equal("QF7", probe.Name);
        Assert.Equal(2, probe.Board);
        Assert.Equal(5, probe.CurrentChannel);
        Assert.True(probe.IsReading);
        Assert.Null(probe.Ok);
    }

    [Fact]
    public void CompleteProbe_StopsReadingAndMarksResult()
    {
        var state = new MeterState();
        var channel = new ChannelConfig { Id = 3, Name = "QF3" };

        state.BeginProbe(channel);
        Thread.Sleep(30);
        state.CompleteProbe(ok: true);

        var probe = state.GetProbe();

        Assert.NotNull(probe);
        Assert.False(probe!.IsReading);
        Assert.True(probe.Ok);
        Assert.True(probe.ElapsedMs > 0, "длительность чтения должна быть измерена");
    }

    [Fact]
    public void CompleteProbe_KeepsLastFailedRead()
    {
        var state = new MeterState();
        var channel = new ChannelConfig { Id = 1, Name = "QF1" };

        state.BeginProbe(channel);
        state.CompleteProbe(ok: false);

        var probe = state.GetProbe();

        Assert.NotNull(probe);
        Assert.False(probe!.IsReading);
        Assert.False(probe.Ok);
    }

    [Fact]
    public void ClearProbe_RemovesState()
    {
        var state = new MeterState();
        state.BeginProbe(new ChannelConfig { Id = 1, Name = "QF1" });

        state.ClearProbe();

        Assert.Null(state.GetProbe());
    }
}
