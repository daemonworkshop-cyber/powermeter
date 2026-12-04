using PowerMeter.Core.Abstractions;
using PowerMeter.Core.I2c;
using PowerMeter.Core.Models;

namespace PowerMeter.Hardware.I2c;

/// <summary>
/// Драйвер платы на MCP3424 (4-канальный АЦП 18 бит, адреса 0x68..0x6F).
/// Готовой .NET-библиотеки под MCP3424 нет (в Iot.Device есть только Mcp3428 —
/// другой чип, 16 бит), поэтому обмен реализован здесь: байт конфигурации,
/// ожидание конверсии и декодирование вынесены в <see cref="Mcp3424Codec"/>.
/// </summary>
public sealed class Mcp3424Chip
{
    private readonly II2cBus _bus;
    private readonly int _address;

    public Mcp3424Chip(II2cBus bus, int address)
    {
        _bus = bus;
        _address = address;
    }

    public int Address => _address;

    /// <summary>Читает все четыре канала платы. Ошибка одного канала не отменяет остальные.</summary>
    public IReadOnlyList<AdcChannelSnapshot> ReadAll(AdcBoardConfig config)
    {
        var readings = new List<AdcChannelSnapshot>(AdcBoardConfig.ChannelCount);

        for (var channel = 0; channel < AdcBoardConfig.ChannelCount; channel++)
        {
            var label = config.GetLabel(channel);

            try
            {
                var voltage = ReadChannelVoltage(channel, config);
                var saturated = Mcp3424Codec.IsSaturated(voltage, config);

                // При упоре в шкалу сопротивление считать нельзя: реальное напряжение
                // выше измеряемого, и любое число будет правдоподобной выдумкой.
                var resistance = saturated
                    ? null
                    : Mcp3424Codec.VoltageToResistance(voltage, config);
                var temperature = config.Sensor == AdcSensorKind.Thermistor
                    ? Mcp3424Codec.ResistanceToTemperature(resistance, config)
                    : null;

                // Null здесь — не ошибка шины, а «величина не считается»:
                // насыщение входа, отсутствие сигнала или температура вне диапазона.
                string? error = null;
                if (config.Sensor != AdcSensorKind.Voltage)
                {
                    if (saturated)
                        error = DescribeSaturation(config);
                    else if (resistance is null)
                        error = DescribeInputProblem(voltage, config);
                    else if (config.Sensor == AdcSensorKind.Thermistor && temperature is null)
                        error = "Температура вне рабочего диапазона: проверьте тип датчика (R0, B) и делитель";
                }

                readings.Add(new AdcChannelSnapshot(
                    channel,
                    label,
                    voltage,
                    resistance,
                    temperature,
                    error));
            }
            catch (Exception ex)
            {
                // Сбой обмена: плата не ответила на этом канале. Помечаем отдельно,
                // иначе сервис отличит «нет связи» от «вход в насыщении» только по тексту.
                readings.Add(new AdcChannelSnapshot(
                    channel,
                    label,
                    null,
                    null,
                    null,
                    ex.Message,
                    IoError: true));
            }
        }

        return readings;
    }

    /// <summary>Один замер канала в режиме one-shot: записать конфигурацию, дождаться, прочитать код.</summary>
    public double ReadChannelVoltage(int channel, AdcBoardConfig config)
    {
        var configuration = Mcp3424Codec.BuildConfig(channel, config.Resolution, config.Gain);
        _bus.Write(_address, new[] { configuration });

        // Даташит: 12 бит — 4.2 мс, 14 — 16.7, 16 — 66.7, 18 — 266.7 мс.
        // Небольшой запас отсекает чтение недоделанного отсчёта.
        var delayMs = (int)Math.Ceiling(config.ConversionTimeMs) + 2;
        Thread.Sleep(delayMs);

        var length = Mcp3424Codec.ReadLength(config.Resolution);
        var raw = _bus.WriteRead(_address, Array.Empty<byte>(), length);

        // Последний байт ответа — конфигурация; бит 7 (RDY) = 1 значит «ещё считает».
        for (var attempt = 0; attempt < 3 && (raw[^1] & 0x80) != 0; attempt++)
        {
            Thread.Sleep(delayMs);
            raw = _bus.WriteRead(_address, Array.Empty<byte>(), length);
        }

        return Mcp3424Codec.DecodeVoltage(raw, config.Resolution, config.ReferenceVoltage, config.Gain);
    }

    /// <summary>Проверяет, отвечает ли плата на своём адресе.</summary>
    public bool Probe() => _bus.Probe(_address);

    /// <summary>
    /// Объясняет, почему с входа нельзя сосчитать сопротивление: в рабочем
    /// делителе напряжение всегда положительное и меньше питания. Частые причины
    /// видны прямо по уровню, поэтому текст конкретный, а не «ошибка чтения».
    /// </summary>
    private static string DescribeInputProblem(double voltage, AdcBoardConfig config)
    {
        if (config.Divider == AdcDividerKind.WheatstoneBridge)
        {
            // В мосте ноль вольт — это баланс, а не отказ. Отрицательное напряжение
            // тоже штатное: датчик стал меньше балансного сопротивления, так ведёт
            // себя NTC при нагреве. Отказом считаются только выходы за пределы моста.
            var bridgeMax = config.SupplyVoltage * config.BridgeResistor1Ohm
                / (config.BridgeResistor1Ohm + config.BridgeResistor2Ohm);
            var bridgeMin = -config.SupplyVoltage * config.BridgeResistor2Ohm
                / (config.BridgeResistor1Ohm + config.BridgeResistor2Ohm);

            if (voltage >= bridgeMax)
                return "Мост в максимуме: проверьте датчик (обрыв) и номиналы R1..R3";

            if (voltage <= bridgeMin)
                return "Мост ниже минимума: датчик закорочен или неверны номиналы R1..R3";

            return "Недостоверное значение: проверьте датчик и номиналы моста";
        }

        if (voltage < 0)
            return "Отрицательное напряжение на входе: проверьте общий провод (IN−) и подключение датчика";

        if (voltage <= 0)
            return "Нет сигнала на входе: проверьте датчик и питание делителя";

        if (voltage >= config.SupplyVoltage)
            return "Вход в насыщении: проверьте делитель, питание и усиление";

        return "Недостоверное значение: проверьте датчик и делитель";
    }

    /// <summary>
    /// Напряжение на входе выше шкалы АЦП: код упёрся в максимум. Частая причина —
    /// делитель, рассчитанный на питание 5 В при внутренней опоре 2.048 В.
    /// </summary>
    private static string DescribeSaturation(AdcBoardConfig config)
    {
        var fullScale = Mcp3424Codec.FullScaleVoltage(config.ReferenceVoltage, config.Gain);
        return string.Format(
            System.Globalization.CultureInfo.InvariantCulture,
            "Напряжение выше шкалы АЦП ({0:0.###} В при усилении ×{1}): уменьшите питание делителя или увеличьте верхний резистор",
            fullScale,
            config.Gain);
    }
}
