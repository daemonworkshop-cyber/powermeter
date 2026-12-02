using PowerMeter.Core.I2c;
using Xunit;

namespace PowerMeter.Tests;

/// <summary>
/// Управляемые часы для проверки фильтра по времени без ожиданий.
/// </summary>
internal sealed class ManualTimeProvider : TimeProvider
{
    private long _timestamp = 10_000_000;

    public override long GetTimestamp() => _timestamp;

    public override long TimestampFrequency => TimeSpan.TicksPerSecond;

    public void Advance(int milliseconds) => _timestamp += milliseconds * TimeSpan.TicksPerMillisecond;
}

public sealed class InputDebouncerTests
{
    private const ushort AllInputs = 0xFFFF;

    [Fact]
    public void FirstSample_IsPublishedImmediately()
    {
        var debouncer = new InputDebouncer(3, 0);

        Assert.Equal(0x0005, debouncer.Filter(0x0005, AllInputs));
        Assert.True(debouncer.Primed);
        Assert.Equal(0x0005, debouncer.Stable);
    }

    [Fact]
    public void SingleSpike_IsIgnored()
    {
        var debouncer = new InputDebouncer(2, 0);
        debouncer.Filter(0x0000, AllInputs);

        Assert.Equal(0x0000, debouncer.Filter(0x0001, AllInputs));

        // Вернулись к исходному уровню — накопленный отсчёт сбрасывается.
        Assert.Equal(0x0000, debouncer.Filter(0x0000, AllInputs));
        Assert.Equal(0x0000, debouncer.Stable);
    }

    [Fact]
    public void StableChange_IsPublishedOnSecondSample()
    {
        var debouncer = new InputDebouncer(2, 0);
        debouncer.Filter(0x0000, AllInputs);

        Assert.Equal(0x0000, debouncer.Filter(0x0001, AllInputs));
        Assert.Equal(0x0001, debouncer.Filter(0x0001, AllInputs));
        Assert.Equal(0x0001, debouncer.Stable);
    }

    [Fact]
    public void ThreeSamples_RequireThreeConsistentReads()
    {
        var debouncer = new InputDebouncer(3, 0);
        debouncer.Filter(0x0000, AllInputs);

        Assert.Equal(0x0000, debouncer.Filter(0x0002, AllInputs));
        Assert.Equal(0x0000, debouncer.Filter(0x0002, AllInputs));
        Assert.Equal(0x0002, debouncer.Filter(0x0002, AllInputs));
    }

    [Fact]
    public void OneSample_DisablesFiltering()
    {
        var debouncer = new InputDebouncer(1, 0);
        debouncer.Filter(0x0000, AllInputs);

        Assert.Equal(0x0004, debouncer.Filter(0x0004, AllInputs));
    }

    [Fact]
    public void LinesOutsideMask_PassThroughImmediately()
    {
        var debouncer = new InputDebouncer(3, 0);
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
        var debouncer = new InputDebouncer(3, 0);
        debouncer.Filter(0x0000, 0);

        Assert.Equal(0x1234, debouncer.Filter(0x1234, 0));
    }

    [Fact]
    public void Reset_RestoresColdStart()
    {
        var debouncer = new InputDebouncer(3, 0);
        debouncer.Filter(0x0000, AllInputs);
        debouncer.Filter(0x0001, AllInputs);

        debouncer.Reset();

        Assert.False(debouncer.Primed);
        Assert.Equal(0x0001, debouncer.Filter(0x0001, AllInputs));
    }

    [Fact]
    public void ResetCandidates_KeepsConfirmedState()
    {
        var debouncer = new InputDebouncer(2, 0);
        debouncer.Filter(0x0005, AllInputs);

        debouncer.ResetCandidates();

        Assert.True(debouncer.Primed);
        Assert.Equal(0x0005, debouncer.Stable);
        // Новое значение всё равно требует подтверждения двумя опросами.
        Assert.Equal(0x0005, debouncer.Filter(0x0004, AllInputs));
        Assert.Equal(0x0004, debouncer.Filter(0x0004, AllInputs));
    }

    [Fact]
    public void LinesAreFilteredIndependently()
    {
        var debouncer = new InputDebouncer(2, 0);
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
        Assert.Equal(expected, new InputDebouncer(value, 0).Samples);
    }

    [Theory]
    [InlineData(-100, 0)]
    [InlineData(100, 100)]
    [InlineData(99999, InputDebouncer.MaxStabilityMs)]
    public void StabilityMs_IsClampedToRange(int value, int expected)
    {
        Assert.Equal(expected, new InputDebouncer(2, value).StabilityMs);
    }

    // --- фильтр по времени ---

    [Fact]
    public void ShortSpike_IsRejectedByTimeFilter()
    {
        // Помеха 100 мс при опросе раз в 100 мс: два отсчёта наберутся,
        // но время стабильности 250 мс не пройдёт — смена не принимается.
        var time = new ManualTimeProvider();
        var debouncer = new InputDebouncer(2, 250, time);

        debouncer.Filter(0x0000, AllInputs);

        time.Advance(100);
        Assert.Equal(0x0000, debouncer.Filter(0xFFFF, AllInputs));

        time.Advance(100);
        Assert.Equal(0x0000, debouncer.Filter(0xFFFF, AllInputs));

        // Выброс закончился.
        time.Advance(100);
        Assert.Equal(0x0000, debouncer.Filter(0x0000, AllInputs));
        Assert.Equal(0x0000, debouncer.Stable);
    }

    [Fact]
    public void LongChange_IsAcceptedAfterStabilityTime()
    {
        var time = new ManualTimeProvider();
        var debouncer = new InputDebouncer(2, 250, time);

        debouncer.Filter(0x0000, AllInputs);

        time.Advance(100);
        Assert.Equal(0x0000, debouncer.Filter(0x0005, AllInputs));

        time.Advance(100);
        Assert.Equal(0x0000, debouncer.Filter(0x0005, AllInputs));

        // Прошло 300 мс от начала смены — состояние принимается.
        time.Advance(150);
        Assert.Equal(0x0005, debouncer.Filter(0x0005, AllInputs));
        Assert.Equal(0x0005, debouncer.Stable);
    }

    [Fact]
    public void RepeatedSpikes_DoNotAccumulateAcrossGaps()
    {
        // Три выброса по 100 мс с возвратом к нулю между ними не должны
        // накопиться в подтверждение: каждый раз счётчик начинается заново.
        var time = new ManualTimeProvider();
        var debouncer = new InputDebouncer(2, 250, time);
        debouncer.Filter(0x0000, AllInputs);

        for (var i = 0; i < 3; i++)
        {
            time.Advance(100);
            debouncer.Filter(0xFFFF, AllInputs);
            time.Advance(100);
            debouncer.Filter(0x0000, AllInputs);
        }

        Assert.Equal(0x0000, debouncer.Stable);
    }

    [Fact]
    public void ZeroStability_UsesSamplesOnly()
    {
        var time = new ManualTimeProvider();
        var debouncer = new InputDebouncer(2, 0, time);
        debouncer.Filter(0x0000, AllInputs);

        // Время не двигается, но двух отсчётов достаточно.
        Assert.Equal(0x0000, debouncer.Filter(0x0002, AllInputs));
        Assert.Equal(0x0002, debouncer.Filter(0x0002, AllInputs));
    }
}
