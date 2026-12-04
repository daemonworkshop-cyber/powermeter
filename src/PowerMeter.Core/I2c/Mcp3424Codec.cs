using PowerMeter.Core.Models;

namespace PowerMeter.Core.I2c;

/// <summary>
/// Чистая логика MCP3424: сборка байта конфигурации, декодирование кодов АЦП
/// и пересчёт напряжения в сопротивление/температуру. Вынесено из драйвера,
/// чтобы проверялось тестами без железа.
/// </summary>
public static class Mcp3424Codec
{
    /// <summary>Нижняя граница достоверной температуры, °C.</summary>
    public const double MinTemperatureC = -60;

    /// <summary>Верхняя граница достоверной температуры, °C.</summary>
    public const double MaxTemperatureC = 250;

    /// <summary>Сколько байт читать за одну конверсию (данные + байт конфигурации).</summary>
    public static int ReadLength(int resolution) => resolution == 18 ? 4 : 3;

    /// <summary>
    /// Байт конфигурации для одного замера (one-shot).
    /// Биты 6-5 — канал, бит 4 — режим (0 = one-shot), биты 3-2 — разрядность,
    /// биты 1-0 — усиление.
    /// </summary>
    public static byte BuildConfig(int channel, int resolution, int gain)
    {
        if (channel is < 0 or > 3)
            throw new ArgumentOutOfRangeException(nameof(channel), "Канал MCP3424 должен быть 0..3");

        var resolutionBits = resolution switch
        {
            12 => 0b00,
            14 => 0b01,
            16 => 0b10,
            18 => 0b11,
            _ => throw new ArgumentOutOfRangeException(nameof(resolution), "Разрядность: 12, 14, 16 или 18")
        };

        var gainBits = gain switch
        {
            1 => 0b00,
            2 => 0b01,
            4 => 0b10,
            8 => 0b11,
            _ => throw new ArgumentOutOfRangeException(nameof(gain), "Усиление: 1, 2, 4 или 8")
        };

        // Бит 7 при записи обязан быть 1 — это команда «начать конверсию» в режиме
        // one-shot (RDY в регистре конфигурации только читается). Без него чип не
        // запускает новое измерение и возвращает защёлкнутое значение предыдущего
        // канала: все четыре канала показывают одно и то же (проверено на железе).
        return (byte)(0x80 | (channel << 5) | (resolutionBits << 2) | gainBits);
    }

    /// <summary>
    /// Декодирует ответ АЦП в вольты. Учитывает знак (двухдополнительный код)
    /// и масштаб: ±ReferenceVoltage / Gain на полной шкале.
    /// </summary>
    public static double DecodeVoltage(ReadOnlySpan<byte> data, int resolution, double referenceVoltage, int gain)
    {
        if (gain <= 0)
            throw new ArgumentOutOfRangeException(nameof(gain));

        var bits = resolution switch
        {
            12 => 12,
            14 => 14,
            16 => 16,
            18 => 18,
            _ => throw new ArgumentOutOfRangeException(nameof(resolution))
        };

        var needed = ReadLength(bits);
        if (data.Length < needed)
            throw new ArgumentException($"Нужно {needed} байт ответа для {bits} бит, получено {data.Length}", nameof(data));

        var raw = bits == 18
            ? (data[0] << 16) | (data[1] << 8) | data[2]
            : (data[0] << 8) | data[1];

        // MCP3424 при отрицательных значениях расширяет знак до полного байта:
        // −10 607 в 18-битном режиме приходит как 0xFFD691, а не как 0x03D691.
        // Без маски такой код читается как 16.5 млн отсчётов, то есть 257 В —
        // показания «взрывались» ровно при переходе входа через ноль (в мосте
        // это температура выше баланса). Маска оставляет только значащие биты.
        raw &= (1 << bits) - 1;

        var signBit = 1 << (bits - 1);
        if ((raw & signBit) != 0)
            raw -= 1 << bits;

        // Шаг кванта: полная шкала ±ReferenceVoltage/Gain на 2^(bits-1) отсчётов.
        var lsb = referenceVoltage / gain / (1 << (bits - 1));
        return raw * lsb;
    }

    /// <summary>
    /// Пересчёт напряжения на входе делителя в сопротивление датчика.
    /// Датчик подключён между входом и землёй, сверху — <see cref="AdcBoardConfig.SeriesOhm"/>
    /// к <see cref="AdcBoardConfig.SupplyVoltage"/>.
    /// Возвращает null, если вход в насыщении: считать сопротивление нельзя,
    /// а NaN/бесконечность нельзя писать в JSON и в скаду.
    /// </summary>
    public static double? VoltageToResistance(double voltage, AdcBoardConfig config)
    {
        if (double.IsNaN(voltage))
            return null;

        if (config.Divider == AdcDividerKind.WheatstoneBridge)
            return BridgeVoltageToResistance(voltage, config);

        var upper = config.SeriesOhm;
        var supply = config.SupplyVoltage;

        // Ноль и отрицательное напряжение недостоверны: в рабочем делителе
        // на входе всегда есть положительное смещение. Ноль — закоротка или
        // нет питания делителя, минус — не подключён общий провод (IN−).
        // Раньше здесь возвращался 0, и интерфейс показывал «0 Ом» без причины.
        if (voltage <= 0)
            return null;

        // Напряжение на входе не может быть больше питания — делитель не сходится.
        if (voltage >= supply)
            return null;

        return upper * voltage / (supply - voltage);
    }

    /// <summary>
    /// Мост Уитстона из трёх резисторов и датчика (схема мануала AB Electronics
    /// «ADC Differential Pi with NTC Thermistors»):
    /// <code>
    /// X = (R2·R3 + R3·(R1+R2)·U/Uпит) / (R1 − (R1+R2)·U/Uпит)
    /// </code>
    /// В отличие от делителя с одним резистором, здесь ноль вольт — это не отказ,
    /// а баланс моста: датчик равен R1·R3/R2.
    /// <para>
    /// Допускаются и положительные, и отрицательные напряжения. MCP3424 —
    /// полностью дифференциальный АЦП с диапазоном кода ±ReferenceVoltage/Gain,
    /// поэтому отрицательная разность измеряется штатно: она означает, что
    /// сопротивление датчика стало МЕНЬШЕ балансного (мост ушёл в другую
    /// полуплоскость). Именно так ведёт себя NTC при нагреве выше температуры
    /// баланса, и раньше такие отсчёты отбрасывались, из-за чего показания
    /// пропадали при нагреве.
    /// </para>
    /// Отбраковываются только выходы за пределы моста: снизу
    /// U = −Uпит·R2/(R1+R2) (сопротивление стремится к нулю — закоротка),
    /// сверху U = +Uпит·R1/(R1+R2) (сопротивление стремится к бесконечности — обрыв).
    /// Обе границы отсекаются проверками знаменателя и знака результата.
    /// </summary>
    public static double? BridgeVoltageToResistance(double voltage, AdcBoardConfig config)
    {
        if (double.IsNaN(voltage))
            return null;

        var supply = config.SupplyVoltage;
        var r1 = config.BridgeResistor1Ohm;
        var r2 = config.BridgeResistor2Ohm;
        var r3 = config.BridgeResistor3Ohm;

        if (supply <= 0 || r1 <= 0 || r2 <= 0 || r3 <= 0)
            return null;

        var ratio = voltage / supply;
        var denominator = r1 - (r1 + r2) * ratio;

        // Знаменатель <= 0 — напряжение дошло до максимума моста: датчик оборван.
        if (denominator <= 0)
            return null;

        var numerator = r2 * r3 + r3 * (r1 + r2) * ratio;
        var resistance = numerator / denominator;

        if (double.IsNaN(resistance) || double.IsInfinity(resistance) || resistance <= 0)
            return null;

        return resistance;
    }

    /// <summary>
    /// Температура терморезистора по модели B-параметра:
    /// 1/T = 1/T0 + ln(R/R0)/B. Возвращает °C или null, если расчёт невозможен.
    /// </summary>
    public static double? ResistanceToTemperature(double? resistanceOhm, AdcBoardConfig config)
    {
        if (resistanceOhm is not double resistance)
            return null;

        if (resistance <= 0 || double.IsInfinity(resistance) || double.IsNaN(resistance))
            return null;

        const double referenceKelvin = 298.15; // 25 °C
        var inverseKelvin = 1.0 / referenceKelvin + Math.Log(resistance / config.ReferenceOhm) / config.Beta;
        if (inverseKelvin <= 0)
            return null;

        var temperature = 1.0 / inverseKelvin - 273.15;

        // Защита от вырожденных значений: датчик оборван или замкнут.
        if (double.IsNaN(temperature) || double.IsInfinity(temperature))
            return null;

        // Малое, но ненулевое напряжение на входе даёт сопротивление в единицы Ом
        // и температуру в тысячи градусов. В щите таких значений не бывает,
        // поэтому вне рабочего диапазона считаем замер недостоверным.
        if (temperature < MinTemperatureC || temperature > MaxTemperatureC)
            return null;

        return temperature;
    }

    /// <summary>Напряжение на входе, при котором достижима максимальная точность.</summary>
    public static double FullScaleVoltage(double referenceVoltage, int gain) => referenceVoltage / gain;

    /// <summary>
    /// Признак упора в шкалу АЦП: код на границе диапазона означает, что реальное
    /// напряжение выше измеряемого, и по такому отсчёту нельзя считать сопротивление.
    /// Без этой проверки делитель 3.7к/3.7к от 5 В (2.5 В на входе при шкале 2.048 В)
    /// давал бы правдоподобное, но ложное сопротивление ≈2.5 кОм и температуру по нему.
    /// </summary>
    public static bool IsSaturated(double voltage, AdcBoardConfig config)
    {
        if (double.IsNaN(voltage))
            return false;

        var fullScale = FullScaleVoltage(config.ReferenceVoltage, config.Gain);

        // Допуск в один шаг кванта: последний достижимый код всегда чуть ниже шкалы.
        var lsb = fullScale / (1 << (config.Resolution - 1));
        return Math.Abs(voltage) >= fullScale - lsb;
    }
}
