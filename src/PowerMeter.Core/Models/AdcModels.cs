namespace PowerMeter.Core.Models;

/// <summary>Что измеряет плата АЦП на каждом канале.</summary>
public enum AdcSensorKind
{
    /// <summary>Терморезистор в делителе с <see cref="AdcBoardConfig.SeriesOhm"/>.</summary>
    Thermistor = 0,

    /// <summary>Просто сопротивление (тот же делитель, но без пересчёта в градусы).</summary>
    Resistance = 1,

    /// <summary>Напряжение на входе канала, вольт.</summary>
    Voltage = 2
}

/// <summary>
/// Схема включения датчика на аналоговом входе.
/// </summary>
public enum AdcDividerKind
{
    /// <summary>
    /// Два плеча: <see cref="AdcBoardConfig.SeriesOhm"/> от питания к входу,
    /// датчик — от входа к земле. Напряжение растёт вместе с сопротивлением датчика.
    /// </summary>
    SeriesDivider = 0,

    /// <summary>
    /// Мост Уитстона из трёх резисторов (схема мануала AB Electronics для
    /// ADC Differential Pi с NTC). Напряжение измеряется как разность плеч,
    /// поэтому при балансе моста оно равно нулю, а не растёт от нуля.
    /// </summary>
    WheatstoneBridge = 1
}

/// <summary>
/// Конфигурация платы на MCP3424 (4-канальный АЦП 18 бит).
/// Платы сидят на адресах 0x68..0x6F и читают датчики температуры
/// (термосопротивления) через делитель с верхним резистором.
/// </summary>
public sealed class AdcBoardConfig
{
    /// <summary>Каналов на MCP3424.</summary>
    public const int ChannelCount = 4;

    /// <summary>Предельная длина подписи: длинные не влезают в карточку и скаду.</summary>
    public const int MaxLabelLength = 32;

    /// <summary>Разрешённые разрядности MCP3424.</summary>
    public static readonly int[] SupportedResolutions = { 12, 14, 16, 18 };

    /// <summary>Разрешённые коэффициенты усиления (PGA) MCP3424.</summary>
    public static readonly int[] SupportedGains = { 1, 2, 4, 8 };

    /// <summary>Адрес на шине I2C (0x68..0x6F).</summary>
    public int Address { get; set; } = 0x68;

    /// <summary>Плата опрашивается сервисом.</summary>
    public bool Enabled { get; set; } = true;

    public AdcSensorKind Sensor { get; set; } = AdcSensorKind.Thermistor;

    /// <summary>Сопротивление терморезистора при 25 °C (R0), Ом.</summary>
    public double ReferenceOhm { get; set; } = 10000.0;

    /// <summary>Коэффициент B терморезистора (например 3950).</summary>
    public double Beta { get; set; } = 3950.0;

    /// <summary>Схема включения датчика: делитель с одним резистором или мост Уитстона.</summary>
    public AdcDividerKind Divider { get; set; } = AdcDividerKind.SeriesDivider;

    /// <summary>Верхний резистор делителя, Ом. Датчик подключён между входом и землёй.</summary>
    public double SeriesOhm { get; set; } = 10000.0;

    /// <summary>Мост Уитстона: R1, Ом (нижнее плечо опорной половины моста).</summary>
    public double BridgeResistor1Ohm { get; set; } = 10000.0;

    /// <summary>Мост Уитстона: R2, Ом (верхнее плечо опорной половины моста).</summary>
    public double BridgeResistor2Ohm { get; set; } = 10000.0;

    /// <summary>Мост Уитстона: R3, Ом (верхнее плечо половины с датчиком).</summary>
    public double BridgeResistor3Ohm { get; set; } = 10000.0;

    /// <summary>Напряжение питания делителя или моста, В (обычно 3.3).</summary>
    public double SupplyVoltage { get; set; } = 3.3;

    /// <summary>Внутренняя опорная на МКП3424, В.</summary>
    public double ReferenceVoltage { get; set; } = 2.048;

    /// <summary>Усиление PGA: 1, 2, 4 или 8. Диапазон входа = ±ReferenceVoltage / Gain.</summary>
    public int Gain { get; set; } = 1;

    /// <summary>Разрядность: 12, 14, 16 или 18 бит. 18 бит — самое точное и самое медленное.</summary>
    public int Resolution { get; set; } = 16;

    /// <summary>Подписи четырёх каналов («Подача», «Обратка», …).</summary>
    public List<string> ChannelLabels { get; set; } = new();

    /// <summary>Подпись канала или пустая строка.</summary>
    public string GetLabel(int channel) =>
        channel >= 0 && channel < ChannelLabels.Count ? ChannelLabels[channel] : string.Empty;

    /// <summary>Время одной конверсии, мс. Нужно для планирования опроса.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public double ConversionTimeMs => Resolution switch
    {
        12 => 1000.0 / 240.0,
        14 => 1000.0 / 60.0,
        16 => 1000.0 / 15.0,
        _ => 1000.0 / 3.75
    };

    /// <summary>Минимальный интервал полного опроса платы (4 канала + запас), мс.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public int MinimumPollIntervalMs => (int)Math.Ceiling(ConversionTimeMs * ChannelCount * 1.1);

    /// <summary>Приводит значения к допустимым: адрес, разрядность, усиление, сопротивления, подписи.</summary>
    public void Normalize()
    {
        if (Address is < 0x08 or > 0x77) Address = 0x68;
        if (!SupportedResolutions.Contains(Resolution)) Resolution = 16;
        if (!SupportedGains.Contains(Gain)) Gain = 1;

        if (ReferenceOhm is < 10 or > 10_000_000) ReferenceOhm = 10000;
        if (Beta is < 100 or > 20000) Beta = 3950;
        if (SeriesOhm is < 10 or > 10_000_000) SeriesOhm = 10000;
        if (BridgeResistor1Ohm is < 10 or > 10_000_000) BridgeResistor1Ohm = 10000;
        if (BridgeResistor2Ohm is < 10 or > 10_000_000) BridgeResistor2Ohm = 10000;
        if (BridgeResistor3Ohm is < 10 or > 10_000_000) BridgeResistor3Ohm = 10000;
        if (!Enum.IsDefined(Divider)) Divider = AdcDividerKind.SeriesDivider;
        if (SupplyVoltage is < 0.5 or > 30) SupplyVoltage = 3.3;
        if (ReferenceVoltage is < 0.5 or > 5) ReferenceVoltage = 2.048;

        ChannelLabels ??= new List<string>();
        var normalized = new List<string>(ChannelCount);
        for (var channel = 0; channel < ChannelCount; channel++)
        {
            var source = channel < ChannelLabels.Count ? ChannelLabels[channel] : null;
            var value = (source ?? string.Empty).Trim();
            if (value.Length > MaxLabelLength)
                value = value[..MaxLabelLength];
            normalized.Add(value);
        }

        ChannelLabels = normalized;
    }

    /// <summary>
    /// Раскрывает сохранённые конфигурации в полный список плат диапазона
    /// <paramref name="firstAddress"/>..+<paramref name="count"/>-1: для адресов без
    /// сохранённой записи подставляется конфигурация по умолчанию. Общая точка
    /// для сервиса опроса и для API, иначе health и страница показывают разное.
    /// </summary>
    public static IReadOnlyList<AdcBoardConfig> ExpandRange(
        IEnumerable<AdcBoardConfig>? saved,
        int firstAddress,
        int count)
    {
        var byAddress = (saved ?? Array.Empty<AdcBoardConfig>())
            .GroupBy(board => board.Address)
            .ToDictionary(group => group.Key, group => group.Last().Clone());

        var result = new List<AdcBoardConfig>(Math.Max(count, 0));

        for (var index = 0; index < count; index++)
        {
            var address = firstAddress + index;
            var config = byAddress.TryGetValue(address, out var existing)
                ? existing
                : new AdcBoardConfig { Address = address };

            config.Normalize();
            result.Add(config);
        }

        return result;
    }

    public AdcBoardConfig Clone() => new()
    {
        Address = Address,
        Enabled = Enabled,
        Sensor = Sensor,
        Divider = Divider,
        ReferenceOhm = ReferenceOhm,
        Beta = Beta,
        SeriesOhm = SeriesOhm,
        BridgeResistor1Ohm = BridgeResistor1Ohm,
        BridgeResistor2Ohm = BridgeResistor2Ohm,
        BridgeResistor3Ohm = BridgeResistor3Ohm,
        SupplyVoltage = SupplyVoltage,
        ReferenceVoltage = ReferenceVoltage,
        Gain = Gain,
        Resolution = Resolution,
        ChannelLabels = new List<string>(ChannelLabels ?? new List<string>())
    };
}

/// <summary>
/// Результат сканирования адресов АЦП.
/// <para>
/// <see cref="Completed"/> = false означает, что шина была недоступна целиком
/// (нет <c>/dev/i2c-N</c>, нет прав). В этом случае конфигурацию плат менять нельзя:
/// иначе пустой результат сканирования удалил бы настроенные платы.
/// </para>
/// </summary>
public sealed record AdcDiscovery(bool Completed, IReadOnlyList<int> Addresses)
{
    public static AdcDiscovery NotPerformed() => new(false, Array.Empty<int>());
}

/// <summary>
/// Показание одного канала платы АЦП.
/// Числовые поля nullable: null означает «значение не применимо или не сосчитано»
/// (обрыв, насыщение входа, не температурный датчик). NaN и бесконечность сюда
/// не попадают — они не сериализуются в JSON и ломают интерфейс и скаду.
/// <para>
/// <see cref="IoError"/> отличает сбой обмена по шине от недостоверного значения:
/// без него плата, которая вообще не отвечает, выглядит как исправная, но
/// с «насыщением входа», и в интерфейсе пропадает разница между причинами.
/// </para>
/// </summary>
public sealed record AdcChannelSnapshot(
    int Channel,
    string Label,
    double? Voltage,
    double? ResistanceOhm,
    double? TemperatureC,
    string? Error,
    bool IoError = false)
{
    /// <summary>Канал вернул осмысленное значение.</summary>
    public bool Valid => Error is null;
}

/// <summary>
/// Состояние платы АЦП на момент последнего опроса.
/// <para>
/// <see cref="Online"/> — плата ответила по шине I2C (транзакция прошла).
/// <see cref="DataValid"/> — хотя бы один канал дал осмысленное значение.
/// Это разные вещи: исправная плата с неподключённым датчиком остаётся
/// <c>Online = true</c> при <c>DataValid = false</c>, иначе в интерфейсе
/// «нет связи» и «вход в насыщении» выглядят одинаково.
/// </para>
/// </summary>
public sealed record AdcBoardSnapshot(
    int Address,
    bool Online,
    bool DataValid,
    bool Enabled,
    AdcSensorKind Sensor,
    IReadOnlyList<AdcChannelSnapshot> Channels,
    string? LastError,
    DateTimeOffset UpdatedAt)
{
    public static AdcBoardSnapshot Disabled(AdcBoardConfig config) => new(
        config.Address,
        Online: false,
        DataValid: false,
        Enabled: false,
        config.Sensor,
        Array.Empty<AdcChannelSnapshot>(),
        "Отключена в настройках",
        DateTimeOffset.UtcNow);

    public static AdcBoardSnapshot Failed(AdcBoardConfig config, string error) => new(
        config.Address,
        Online: false,
        DataValid: false,
        config.Enabled,
        config.Sensor,
        Array.Empty<AdcChannelSnapshot>(),
        error,
        DateTimeOffset.UtcNow);
}
