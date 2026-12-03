using PowerMeter.Core.Models;
using Xunit;

namespace PowerMeter.Tests;

public sealed class AdcBoardConfigTests
{
    [Fact]
    public void ExpandRange_CreatesDefaultsForWholeRange()
    {
        var boards = AdcBoardConfig.ExpandRange(null, 0x68, 8);

        Assert.Equal(8, boards.Count);
        Assert.Equal(0x68, boards[0].Address);
        Assert.Equal(0x6F, boards[^1].Address);
        Assert.All(boards, board =>
        {
            Assert.True(board.Enabled);
            Assert.Equal(AdcSensorKind.Thermistor, board.Sensor);
            Assert.Equal(AdcBoardConfig.ChannelCount, board.ChannelLabels.Count);
        });
    }

    [Fact]
    public void ExpandRange_AppliesSavedOverridesByAddress()
    {
        var saved = new[]
        {
            new AdcBoardConfig { Address = 0x69, Enabled = false, Beta = 3435, ChannelLabels = new List<string> { "Подача" } }
        };

        var boards = AdcBoardConfig.ExpandRange(saved, 0x68, 4);

        Assert.Equal(4, boards.Count);
        Assert.False(boards[1].Enabled);
        Assert.Equal(3435, boards[1].Beta);
        Assert.Equal("Подача", boards[1].GetLabel(0));
        Assert.True(boards[0].Enabled);
    }

    [Fact]
    public void ExpandRange_IgnoresAddressesOutsideRange()
    {
        var saved = new[]
        {
            new AdcBoardConfig { Address = 0x50, Beta = 2000 }
        };

        var boards = AdcBoardConfig.ExpandRange(saved, 0x68, 2);

        Assert.Equal(2, boards.Count);
        Assert.All(boards, board => Assert.Equal(3950, board.Beta));
    }

    [Fact]
    public void ExpandRange_NormalizesSavedValues()
    {
        var saved = new[]
        {
            new AdcBoardConfig { Address = 0x68, Resolution = 13, Gain = 3, ReferenceOhm = 1 }
        };

        var board = AdcBoardConfig.ExpandRange(saved, 0x68, 1)[0];

        Assert.Equal(16, board.Resolution);
        Assert.Equal(1, board.Gain);
        Assert.Equal(10000, board.ReferenceOhm);
    }
}
