using PowerMeter.Core.I2c;
using PowerMeter.Core.Models;
using Xunit;

namespace PowerMeter.Tests;

public sealed class Mcp3424CodecTests
{
    [Theory]
    [InlineData(0, 16, 1, 0x88)]
    [InlineData(1, 16, 1, 0xA8)]
    [InlineData(2, 16, 1, 0xC8)]
    [InlineData(3, 16, 1, 0xE8)]
    [InlineData(0, 12, 1, 0x80)]
    [InlineData(0, 18, 8, 0x8F)]
    [InlineData(1, 14, 2, 0xA5)]
    public void BuildConfig_PacksChannelResolutionGain(int channel, int resolution, int gain, int expected)
    {
        Assert.Equal((byte)expected, Mcp3424Codec.BuildConfig(channel, resolution, gain));
    }

    [Fact]
    public void BuildConfig_RejectsInvalidChannel()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => Mcp3424Codec.BuildConfig(4, 16, 1));
    }

    [Theory]
    [InlineData(12, 3)]
    [InlineData(14, 3)]
    [InlineData(16, 3)]
    [InlineData(18, 4)]
    public void ReadLength_MatchesConversionFrame(int resolution, int expected)
    {
        Assert.Equal(expected, Mcp3424Codec.ReadLength(resolution));
    }

    [Fact]
    public void DecodeVoltage_16bit_PositiveFullScale()
    {
        // 0x7FFF при 16 битах и опоре 2.048 В — почти +2.048 В.
        var voltage = Mcp3424Codec.DecodeVoltage(new byte[] { 0x7F, 0xFF, 0x00 }, 16, 2.048, 1);
        Assert.Equal(2.048 - 2.048 / 32768, voltage, 6);
    }

    [Fact]
    public void DecodeVoltage_16bit_NegativeFullScale()
    {
        var voltage = Mcp3424Codec.DecodeVoltage(new byte[] { 0x80, 0x00, 0x00 }, 16, 2.048, 1);
        Assert.Equal(-2.048, voltage, 6);
    }

    [Fact]
    public void DecodeVoltage_18bit_UsesThreeDataBytes()
    {
        // Положительная половина шкалы 18 бит: 0x1FFFF.
        var positive = Mcp3424Codec.DecodeVoltage(new byte[] { 0x01, 0xFF, 0xFF, 0x00 }, 18, 2.048, 1);
        Assert.True(positive > 1.99 && positive < 2.05, $"Получено {positive}");

        // Отрицательная половина: 0x20000 — знаковый бит.
        var negative = Mcp3424Codec.DecodeVoltage(new byte[] { 0x02, 0x00, 0x00, 0x00 }, 18, 2.048, 1);
        Assert.Equal(-2.048, negative, 6);
    }

    [Fact]
    public void DecodeVoltage_18bit_NegativeWithSignExtendedByte()
    {
        // На железе отрицательные значения приходят с расширением знака до всего
        // байта: −10 607 в 18-битном режиме отдаётся как 0xFFD691, а не 0x03D691.
        // До маски такой код читался как 16.5 млн отсчётов — 257 В вместо −0.17 В,
        // и показания «взрывались» ровно при переходе входа через ноль.
        var voltage = Mcp3424Codec.DecodeVoltage(new byte[] { 0xFF, 0xD6, 0x91, 0x00 }, 18, 2.048, 1);

        Assert.Equal(-10607 * (2.048 / 131072), voltage, 6);
        Assert.True(voltage > -0.2 && voltage < -0.15, $"Получено {voltage}");
    }

    [Fact]
    public void DecodeVoltage_AppliesGain()
    {
        // При усилении ×2 полная шкала вдвое меньше.
        var voltage = Mcp3424Codec.DecodeVoltage(new byte[] { 0x7F, 0xFF, 0x00 }, 16, 2.048, 2);
        Assert.Equal(2.048 / 2 - 2.048 / 2 / 32768, voltage, 6);
    }

    [Fact]
    public void DecodeVoltage_RejectsShortFrame()
    {
        Assert.Throws<ArgumentException>(() =>
            Mcp3424Codec.DecodeVoltage(new byte[] { 0x00, 0x00 }, 18, 2.048, 1));
    }

    [Theory]
    [InlineData(1.65, 10000.0, 3.3, 10000.0)]
    [InlineData(0.165, 10000.0, 3.3, 526.3)]
    public void VoltageToResistance_UsesDivider(double voltage, double series, double supply, double expected)
    {
        var config = new AdcBoardConfig { SeriesOhm = series, SupplyVoltage = supply };
        var actual = Mcp3424Codec.VoltageToResistance(voltage, config);
        Assert.NotNull(actual);
        Assert.Equal(expected, actual.Value, 1);
    }

    [Theory]
    [InlineData(0.0)]
    [InlineData(-0.128)]
    [InlineData(-2.048)]
    public void VoltageToResistance_NoSignal_ReturnsNull(double voltage)
    {
        // Ноль — закоротка или нет питания делителя, минус — не подключён IN−.
        // Отдаём null, чтобы интерфейс показал причину, а не «0 Ом».
        var config = new AdcBoardConfig { SeriesOhm = 10000, SupplyVoltage = 3.3 };
        Assert.Null(Mcp3424Codec.VoltageToResistance(voltage, config));
    }

    [Fact]
    public void VoltageToResistance_SaturatedInput_ReturnsNull()
    {
        // Вход не может быть выше питания делителя: вместо бесконечности — null,
        // иначе NaN/Infinity попадут в JSON и сломают интерфейс и скаду.
        var config = new AdcBoardConfig { SeriesOhm = 10000, SupplyVoltage = 3.3 };
        Assert.Null(Mcp3424Codec.VoltageToResistance(3.3, config));
        Assert.Null(Mcp3424Codec.VoltageToResistance(4.0, config));
    }

    [Fact]
    public void BridgeVoltageToResistance_AtBalance_ReturnsNominal()
    {
        // Мост Уитстона из трёх равных резисторов сбалансирован при нуле вольт:
        // сопротивление датчика равно номиналу. В отличие от делителя с одним
        // резистором ноль здесь — рабочая точка, а не отказ.
        var config = new AdcBoardConfig
        {
            Divider = AdcDividerKind.WheatstoneBridge,
            BridgeResistor1Ohm = 10000,
            BridgeResistor2Ohm = 10000,
            BridgeResistor3Ohm = 10000,
            SupplyVoltage = 3.3
        };

        Assert.Equal(10000.0, Mcp3424Codec.VoltageToResistance(0.0, config)!.Value, 3);
    }

    [Fact]
    public void BridgeVoltageToResistance_MatchesManualFormula()
    {
        // Формула мануала AB Electronics (ADC Differential Pi + NTC):
        // X = (R2·R3 + R3·(R1+R2)·U/Uпит) / (R1 − (R1+R2)·U/Uпит).
        var config = new AdcBoardConfig
        {
            Divider = AdcDividerKind.WheatstoneBridge,
            BridgeResistor1Ohm = 10000,
            BridgeResistor2Ohm = 10000,
            BridgeResistor3Ohm = 10000,
            SupplyVoltage = 3.3
        };

        const double voltage = 0.5;
        var ratio = voltage / 3.3;
        var expected = (10000.0 * 10000.0 + 10000.0 * 20000.0 * ratio)
            / (10000.0 - 20000.0 * ratio);

        Assert.Equal(expected, Mcp3424Codec.VoltageToResistance(voltage, config)!.Value, 6);
    }

    [Fact]
    public void BridgeVoltageToResistance_ThreeResistorsOfThreePointEightKiloOhm()
    {
        // Плата с тремя резисторами по 3.8 кОм: баланс при 3.8 кОм, а 7 кОм
        // датчика дают 0.4889 В — это и есть контрольное напряжение для замера.
        var config = new AdcBoardConfig
        {
            Divider = AdcDividerKind.WheatstoneBridge,
            BridgeResistor1Ohm = 3800,
            BridgeResistor2Ohm = 3800,
            BridgeResistor3Ohm = 3800,
            SupplyVoltage = 3.3
        };

        Assert.Equal(3800.0, Mcp3424Codec.VoltageToResistance(0.0, config)!.Value, 3);
        Assert.Equal(7000.0, Mcp3424Codec.VoltageToResistance(0.4889, config)!.Value, 0);
    }

    [Fact]
    public void BridgeVoltageToResistance_OpenSensor_ReturnsNull()
    {
        // Максимум моста Uпит·R1/(R1+R2): знаменатель обращается в ноль,
        // сопротивление датчика стремится к бесконечности — это обрыв.
        var config = new AdcBoardConfig
        {
            Divider = AdcDividerKind.WheatstoneBridge,
            BridgeResistor1Ohm = 10000,
            BridgeResistor2Ohm = 10000,
            BridgeResistor3Ohm = 10000,
            SupplyVoltage = 3.3
        };

        Assert.Null(Mcp3424Codec.VoltageToResistance(1.65, config));
        Assert.Null(Mcp3424Codec.VoltageToResistance(2.0, config));
    }

    [Fact]
    public void BridgeVoltageToResistance_NegativeVoltage_IsBelowBalance()
    {
        // MCP3424 дифференциальный: отрицательное напряжение — штатный уход моста
        // в другую полуплоскость. Датчик стал МЕНЬШЕ балансного сопротивления
        // (NTC нагрелся выше температуры баланса), и отсчёт обязан считаться,
        // иначе показания пропадают при нагреве.
        var config = new AdcBoardConfig
        {
            Divider = AdcDividerKind.WheatstoneBridge,
            BridgeResistor1Ohm = 10000,
            BridgeResistor2Ohm = 10000,
            BridgeResistor3Ohm = 10000,
            SupplyVoltage = 3.3
        };

        var below = Mcp3424Codec.VoltageToResistance(-0.01, config);

        Assert.NotNull(below);
        Assert.True(below < 10000, $"Ниже баланса ожидалось сопротивление меньше 10 кОм, получено {below}");
        Assert.InRange(below!.Value, 9870, 9890);
    }

    [Fact]
    public void BridgeVoltageToResistance_BeyondLowerLimit_ReturnsNull()
    {
        // Нижняя граница моста −Uпит·R2/(R1+R2) = −1.65 В при равных плечах:
        // дальше числитель становится отрицательным, то есть сопротивление
        // стремится к нулю — это закоротка, а не значение.
        var config = new AdcBoardConfig
        {
            Divider = AdcDividerKind.WheatstoneBridge,
            BridgeResistor1Ohm = 10000,
            BridgeResistor2Ohm = 10000,
            BridgeResistor3Ohm = 10000,
            SupplyVoltage = 3.3
        };

        Assert.Null(Mcp3424Codec.VoltageToResistance(-1.65, config));
        Assert.Null(Mcp3424Codec.VoltageToResistance(-2.0, config));
    }

    [Fact]
    public void BridgeVoltageToResistance_NegativeVoltage_GivesHotterTemperature()
    {
        // Плата с тремя резисторами по 3.8 кОм: баланс приходится на 25 °C,
        // поэтому нагрев даёт отрицательное напряжение. Проверяем весь путь
        // «напряжение → сопротивление → температура», который раньше обрывался.
        var config = new AdcBoardConfig
        {
            Divider = AdcDividerKind.WheatstoneBridge,
            BridgeResistor1Ohm = 3800,
            BridgeResistor2Ohm = 3800,
            BridgeResistor3Ohm = 3800,
            SupplyVoltage = 3.3,
            ReferenceOhm = 3800,
            Beta = 3950
        };

        var resistance = Mcp3424Codec.VoltageToResistance(-0.5, config);
        Assert.NotNull(resistance);
        Assert.InRange(resistance!.Value, 1950, 2120);

        var temperature = Mcp3424Codec.ResistanceToTemperature(resistance, config);
        Assert.NotNull(temperature);
        Assert.InRange(temperature!.Value, 37, 42);
    }

    [Fact]
    public void ResistanceToTemperature_AtNominalResistance_IsTwentyFive()
    {
        var config = new AdcBoardConfig { ReferenceOhm = 10000, Beta = 3950 };
        var temperature = Mcp3424Codec.ResistanceToTemperature(10000, config);
        Assert.NotNull(temperature);
        Assert.Equal(25.0, temperature.Value, 3);
    }

    [Fact]
    public void ResistanceToTemperature_OutOfRange_ReturnsNull()
    {
        // Обрыв (null) и нулевое сопротивление не дают температуры: null, а не NaN.
        var config = new AdcBoardConfig { ReferenceOhm = 10000, Beta = 3950 };
        Assert.Null(Mcp3424Codec.ResistanceToTemperature(null, config));
        Assert.Null(Mcp3424Codec.ResistanceToTemperature(0, config));
    }

    [Theory]
    [InlineData(1.0)]      // почти закоротка: тысячи градусов
    [InlineData(0.06)]
    public void ResistanceToTemperature_Implausible_ReturnsNull(double resistance)
    {
        // Малое ненулевое напряжение даёт единицы Ом и температуру в тысячи градусов.
        // Такое значение недостоверно и не должно попадать в интерфейс и скаду.
        var config = new AdcBoardConfig { ReferenceOhm = 10000, Beta = 3950 };
        var temperature = Mcp3424Codec.ResistanceToTemperature(resistance, config);
        Assert.True(temperature is null, $"Ожидался null, получено {temperature}");
    }

    [Fact]
    public void ResistanceToTemperature_HigherResistance_IsColder()
    {
        var config = new AdcBoardConfig { ReferenceOhm = 10000, Beta = 3950 };
        var cold = Mcp3424Codec.ResistanceToTemperature(15000, config);
        Assert.True(cold is < 25 and > -60, $"Получено {cold}");
    }

    [Fact]
    public void Normalize_FixesOutOfRangeValues()
    {
        var config = new AdcBoardConfig
        {
            Address = 0x02,
            Resolution = 13,
            Gain = 3,
            ReferenceOhm = 1,
            Beta = 10,
            SeriesOhm = 1,
            SupplyVoltage = 100,
            ReferenceVoltage = 0.1,
            ChannelLabels = new List<string> { "  Подача  ", new string('x', 50) }
        };

        config.Normalize();

        Assert.Equal(0x68, config.Address);
        Assert.Equal(16, config.Resolution);
        Assert.Equal(1, config.Gain);
        Assert.Equal(10000, config.ReferenceOhm);
        Assert.Equal(3950, config.Beta);
        Assert.Equal(3.3, config.SupplyVoltage, 3);
        Assert.Equal(2.048, config.ReferenceVoltage, 3);
        Assert.Equal(AdcBoardConfig.ChannelCount, config.ChannelLabels.Count);
        Assert.Equal("Подача", config.ChannelLabels[0]);
        Assert.Equal(AdcBoardConfig.MaxLabelLength, config.ChannelLabels[1].Length);
    }

    [Theory]
    [InlineData(2.048, 1, true)]    // упор в верхнюю шкалу
    [InlineData(-2.048, 1, true)]   // упор в нижнюю
    [InlineData(1.65, 1, false)]    // рабочий делитель от 3.3 В
    [InlineData(1.75, 1, false)]    // делитель 3.7к/6.8к от 5 В
    public void IsSaturated_DetectsScaleOverflow(double voltage, int gain, bool expected)
    {
        var config = new AdcBoardConfig { ReferenceVoltage = 2.048, Gain = gain, Resolution = 16 };
        Assert.Equal(expected, Mcp3424Codec.IsSaturated(voltage, config));
    }

    [Fact]
    public void IsSaturated_UsesFullScaleOfCurrentGain()
    {
        var config = new AdcBoardConfig { ReferenceVoltage = 2.048, Gain = 2, Resolution = 16 };

        // При усилении ×2 шкала 1.024 В: 1.5 В — уже перегруз.
        Assert.True(Mcp3424Codec.IsSaturated(1.5, config));
        Assert.False(Mcp3424Codec.IsSaturated(1.0, config));
    }

    [Theory]
    [InlineData(12, 17)]   // 4 канала по 4.2 мс + запас
    [InlineData(18, 1174)] // 4 канала по 266.7 мс + запас
    public void MinimumPollInterval_GrowsWithResolution(int resolution, int expectedMinimum)
    {
        var config = new AdcBoardConfig { Resolution = resolution };
        Assert.True(config.MinimumPollIntervalMs >= expectedMinimum,
            $"Для {resolution} бит ожидалось >= {expectedMinimum}, получено {config.MinimumPollIntervalMs}");
    }
}
