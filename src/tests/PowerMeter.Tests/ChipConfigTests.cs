using PowerMeter.Core.Models;
using Xunit;

namespace PowerMeter.Tests;

public sealed class ChipConfigTests
{
    [Fact]
    public void NormalizeLabels_PadsToSixteenAndTrims()
    {
        var chip = new ChipConfig
        {
            LineLabels = new List<string> { "  Насос ", "Свет" }
        };

        chip.NormalizeLabels();

        Assert.Equal(ChipConfig.LineCount, chip.LineLabels.Count);
        Assert.Equal("Насос", chip.LineLabels[0]);
        Assert.Equal("Свет", chip.LineLabels[1]);
        Assert.All(chip.LineLabels.Skip(2), value => Assert.Equal(string.Empty, value));
    }

    [Fact]
    public void NormalizeLabels_TruncatesTooLongLabels()
    {
        var chip = new ChipConfig
        {
            LineLabels = new List<string> { new string('x', 200) }
        };

        chip.NormalizeLabels();

        Assert.Equal(ChipConfig.MaxLabelLength, chip.LineLabels[0].Length);
    }

    [Fact]
    public void NormalizeLabels_ReplacesNullEntriesWithEmptyString()
    {
        var chip = new ChipConfig
        {
            LineLabels = new List<string> { null!, null! }
        };

        chip.NormalizeLabels();

        Assert.Equal(ChipConfig.LineCount, chip.LineLabels.Count);
        Assert.All(chip.LineLabels, value => Assert.Equal(string.Empty, value));
    }

    [Fact]
    public void GetLabel_ReturnsEmptyForUnsetAndOutOfRangeLines()
    {
        var chip = new ChipConfig();
        chip.NormalizeLabels();
        chip.LineLabels[3] = "Вентилятор";

        Assert.Equal("Вентилятор", chip.GetLabel(3));
        Assert.Equal(string.Empty, chip.GetLabel(0));
        Assert.Equal(string.Empty, chip.GetLabel(-1));
        Assert.Equal(string.Empty, chip.GetLabel(999));
    }

    [Fact]
    public void Clone_CopiesLabelsIndependently()
    {
        var chip = new ChipConfig
        {
            LineLabels = Enumerable.Repeat("вход", ChipConfig.LineCount).ToList()
        };

        var clone = chip.Clone();
        clone.LineLabels[0] = "изменено";

        Assert.Equal("вход", chip.LineLabels[0]);
        Assert.Equal("изменено", clone.LineLabels[0]);
    }
}
