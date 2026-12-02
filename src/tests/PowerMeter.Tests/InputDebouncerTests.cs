using PowerMeter.Core.I2c;
using Xunit;

namespace PowerMeter.Tests;

public sealed class InputDebouncerTests
{
    private const ushort AllInputs = 0xFFFF;

    [Fact]
    public void FirstSample_IsPublishedImmediately()
    {
        var debouncer = new InputDebouncer(3);

        Assert.Equal(0x0005, debouncer.Filter(0x0005, AllInputs));
        Assert.True(debouncer.Primed);
        Assert.Equal(0x0005, debouncer.Stable);
    }

    [Fact]
    public void SingleSpike_IsIgnored()
    {
        var debouncer = new InputDebouncer(2);
        debouncer.Filter(0x0000, AllInputs);

        Assert.Equal(0x0000, debouncer.Filter(0x0001, AllInputs));

        // Вернулись к исходному уровню — накопленный отсчёт сбрасывается.
        Assert.Equal(0x0000, debouncer.Filter(0x0000, AllInputs));
        Assert.Equal(0x0000, debouncer.Stable);
    }

    [Fact]
    public void StableChange_IsPublishedOnSecondSample()
    {
        var debouncer = new InputDebouncer(2);
        debouncer.Filter(0x0000, AllInputs);

        Assert.Equal(0x0000, debouncer.Filter(0x0001, AllInputs));
        Assert.Equal(0x0001, debouncer.Filter(0x0001, AllInputs));
        Assert.Equal(0x0001, debouncer.Stable);
    }

    [Fact]
    public void ThreeSamples_RequireThreeConsistentReads()
    {
        var debouncer = new InputDebouncer(3);
        debouncer.Filter(0x0000, AllInputs);

        Assert.Equal(0x0000, debouncer.Filter(0x0002, AllInputs));
        Assert.Equal(0x0000, debouncer.Filter(0x0002, AllInputs));
        Assert.Equal(0x0002, debouncer.Filter(0x0002, AllInputs));
    }

    [Fact]
    public void OneSample_DisablesFiltering()
    {
        var debouncer = new InputDebouncer(1);
        debouncer.Filter(0x0000, AllInputs);

        Assert.Equal(0x0004, debouncer.Filter(0x0004, AllInputs));
    }

    [Fact]
    public void LinesOutsideMask_PassThroughImmediately()
    {
        var debouncer = new InputDebouncer(3);
        debouncer.Filter(0x0000, AllInputs);

        // Бит 5 — выход, должен появиться сразу; бит 0 — вход, ждёт подтверждения.
        var mask = (ushort)(AllInputs & ~(1 << 5));
        var result = debouncer.Filter(0x0021, mask);

        Assert.NotEqual(0, result & 0x0020);
        Assert.Equal(0, result & 0x0001);
    }

    [Fact]
    public void FullyOutputChip_PassesRawState()
    {
        var debouncer = new InputDebouncer(3);
        debouncer.Filter(0x0000, 0);

        Assert.Equal(0x1234, debouncer.Filter(0x1234, 0));
    }

    [Fact]
    public void Reset_RestoresColdStart()
    {
        var debouncer = new InputDebouncer(3);
        debouncer.Filter(0x0000, AllInputs);
        debouncer.Filter(0x0001, AllInputs);

        debouncer.Reset();

        Assert.False(debouncer.Primed);
        Assert.Equal(0x0001, debouncer.Filter(0x0001, AllInputs));
    }

    [Fact]
    public void LinesAreFilteredIndependently()
    {
        var debouncer = new InputDebouncer(2);
        debouncer.Filter(0x0000, AllInputs);

        Assert.Equal(0x0000, debouncer.Filter(0x0003, AllInputs));
        Assert.Equal(0x0001, debouncer.Filter(0x0001, AllInputs));

        // Бит 1 так и не подтвердился двумя опросами подряд.
        Assert.Equal(0x0001, debouncer.Stable);
    }

    [Theory]
    [InlineData(0, 1)]
    [InlineData(-5, 1)]
    [InlineData(99, InputDebouncer.MaxSamples)]
    public void Samples_AreClampedToRange(int value, int expected)
    {
        Assert.Equal(expected, new InputDebouncer(value).Samples);
    }
}
