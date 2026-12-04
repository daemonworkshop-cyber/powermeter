namespace PowerMeter.Core.Models;

public enum MeasurementSourceKind
{
    Node,
    Simulated
}

/// <summary>
/// Раскладка пинов I2C и измерителя. Обе пары всегда меняются местами вместе,
/// поэтому это один переключатель, а не два независимых параметра.
/// </summary>
public enum I2cLayout
{
    /// <summary>
    /// Платы реле на физических 27/28 — шина I2C0 (i2c_vc, обычно /dev/i2c-11).
    /// Измеритель занимает физические 3/5: disable = wiringPi 8, board2 = 9.
    /// </summary>
    I2c0,

    /// <summary>
    /// Платы реле на физических 3/5 — штатная шина I2C1 (/dev/i2c-1).
    /// Измеритель переведён на физические 29/31: disable = wiringPi 21, board2 = 22.
    /// Требует перепайки двух проводов на плате измерителя.
    /// </summary>
    I2c1
}

/// <summary>Допустимые значения <see cref="MeterSettings.Driver"/>.</summary>
public static class DriverNames
{
    public const string Cs5490 = "CS5490";
    public const string Cs5463 = "cs5463";
    public const string Auto = "auto";

    /// <summary>Приводит произвольную строку к одному из допустимых значений.</summary>
    public static string Normalize(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return Cs5490;

        var trimmed = value.Trim();
        if (trimmed.Equals(Auto, StringComparison.OrdinalIgnoreCase))
            return Auto;
        if (trimmed.Equals(Cs5463, StringComparison.OrdinalIgnoreCase))
            return Cs5463;
        return Cs5490;
    }
}

/// <summary>
/// Настройки сервиса. Хранятся в таблице Settings и переопределяются appsettings.json.
/// </summary>
public sealed class MeterSettings
{
    public string DeviceName { get; set; } = "PowerMeter";

    /// <summary>Множитель канала напряжения (как VoltageScale в PiPowerMeter).</summary>
    public double VoltageScale { get; set; } = 354.0;

    /// <summary>Время одного измерения в секундах.</summary>
    public double SampleTime { get; set; } = 1.0;

    public MeasurementSourceKind Source { get; set; } = MeasurementSourceKind.Node;

    /// <summary>
    /// Драйвер измерителя: CS5490 (UART), cs5463 (SPI) или auto.
    /// Auto определяет плату по пину 22, но этот признак ненадёжен, если пин
    /// остался в output от предыдущего запуска cs5463. CS5463 занимает
    /// физические пины 3 (SDA) и 5 (SCL), поэтому при подключённых платах
    /// расширения нужен CS5490.
    /// </summary>
    public string Driver { get; set; } = DriverNames.Cs5490;

    public string NodeExecutable { get; set; } = "node";

    /// <summary>Путь к скрипту моста. Пусто = bridge/reader.js рядом с приложением.</summary>
    public string BridgeScript { get; set; } = string.Empty;

    /// <summary>Каталог PiPowerMeter-master с нативными модулями CS5490/cs5463.</summary>
    public string DriverRoot { get; set; } = string.Empty;

    /// <summary>
    /// Номер шины I2C (<c>/dev/i2c-N</c>). -1 = автоопределение: перебрать
    /// доступные шины и выбрать ту, где отвечает чип по <see cref="FirstBoardAddress"/>.
    /// Платы реле подключены к физическим пинам 27/28 — это I2C0 (i2c_vc),
    /// отдельный контроллер bcm2835, который на Raspberry Pi OS обычно виден
    /// как /dev/i2c-11. Нумерация зависит от ядра и оверлеев, поэтому авто
    /// (перебор с проверкой ответа чипа) и стоит по умолчанию.
    /// </summary>
    public int I2cBusId { get; set; } = -1;

    /// <summary>
    /// Раскладка пинов I2C и измерителя. Определяет, какие физические линии
    /// отданы шине I2C, а какие — драйверу измерителя (disable и board2).
    /// Меняется в веб-интерфейсе; при следующем старте моста карта применяется
    /// без правки JS-драйвера.
    /// </summary>
    public I2cLayout Layout { get; set; } = I2cLayout.I2c0;

    /// <summary>
    /// Пины шины I2C в BCM-нумерации: 2/3 для I2C1 (физ. 3/5) и 0/1 для I2C0
    /// (физ. 27/28). Мост возвращает их в режим ALT0 перед открытием драйвера.
    /// </summary>
    public IReadOnlyList<int> I2cBcmPins => Layout == I2cLayout.I2c1 ? new[] { 2, 3 } : new[] { 0, 1 };

    /// <summary>Пин disable измерителя в нумерации wiringPi (не физической).</summary>
    public int MeterPinDisable => Layout == I2cLayout.I2c1 ? 21 : 8;

    /// <summary>Пин board2 измерителя в нумерации wiringPi (не физической).</summary>
    public int MeterPinBoard2 => Layout == I2cLayout.I2c1 ? 22 : 9;

    public int FirstBoardAddress { get; set; } = 0x20;

    public int ChipCount { get; set; } = 8;

    /// <summary>
    /// Опрашивать платы АЦП (MCP3424, датчики температуры) на шине I2C.
    /// Адреса плат — <see cref="AdcFirstAddress"/>..+<see cref="AdcCount"/>-1 (0x68..0x6F).
    /// </summary>
    public bool AdcEnabled { get; set; } = true;

    /// <summary>Первый адрес платы АЦП MCP3424 (по умолчанию 0x68).</summary>
    public int AdcFirstAddress { get; set; } = 0x68;

    /// <summary>Сколько адресов АЦП перебирать (0x68..0x6F — максимум восемь).</summary>
    public int AdcCount { get; set; } = 8;

    /// <summary>Период опроса плат расширения, мс.</summary>
    public int BoardPollIntervalMs { get; set; } = 500;

    /// <summary>
    /// Сколько одинаковых опросов подряд должно подтвердить смену состояния входа.
    /// 1 = фильтр выключен.
    /// </summary>
    public int InputDebounceSamples { get; set; } = 2;

    /// <summary>
    /// Минимальное время (мс), которое смена входа должна продержаться, чтобы её
    /// приняли. Второе условие фильтра, независимое от периода опроса: короткие
    /// выбросы помехи отсекаются при любой настройке опроса. 0 = только по числу отсчётов.
    /// </summary>
    public int InputDebounceMs { get; set; } = 250;

    /// <summary>Период опроса измерительного чипа, мс. 0 = без паузы между каналами.</summary>
    public int MeasurementIntervalMs { get; set; } = 200;

    public int ModbusPort { get; set; } = 502;

    public byte ModbusUnitId { get; set; } = 1;

    /// <summary>Включить сервер Modbus TCP.</summary>
    public bool ModbusEnabled { get; set; } = true;

    /// <summary>Включить опрос I2C. На машинах без шины выключается, чтобы не засорять лог.</summary>
    public bool I2cEnabled { get; set; } = true;

    public string DatabasePath { get; set; } = "powermeter.db";

    /// <summary>Сколько последних измерений на канал отдавать в API.</summary>
    public int LatestMeasurementsLimit { get; set; } = 500;

    public MeterSettings Clone() => (MeterSettings)MemberwiseClone();

    /// <summary>Приводит значения к допустимым диапазонам.</summary>
    public MeterSettings Normalize()
    {
        if (FirstBoardAddress is < 0x08 or > 0x77) FirstBoardAddress = 0x20;
        ChipCount = Math.Clamp(ChipCount, 1, 8);
        if (FirstBoardAddress + ChipCount > 0x78) ChipCount = 0x78 - FirstBoardAddress;
        if (AdcFirstAddress is < 0x08 or > 0x77) AdcFirstAddress = 0x68;
        AdcCount = Math.Clamp(AdcCount, 1, 8);
        if (AdcFirstAddress + AdcCount > 0x78) AdcCount = 0x78 - AdcFirstAddress;
        // -1 = автоопределение шины, 0..20 — явный номер /dev/i2c-N.
        I2cBusId = Math.Clamp(I2cBusId, -1, 20);
        BoardPollIntervalMs = Math.Clamp(BoardPollIntervalMs, 100, 5000);
        InputDebounceSamples = Math.Clamp(InputDebounceSamples, 1, 10);
        InputDebounceMs = Math.Clamp(InputDebounceMs, 0, 5000);
        MeasurementIntervalMs = Math.Clamp(MeasurementIntervalMs, 0, 60000);
        ModbusPort = Math.Clamp(ModbusPort, 1, 65535);
        if (ModbusUnitId == 0) ModbusUnitId = 1;
        SampleTime = Math.Clamp(SampleTime, 0.1, 300);
        VoltageScale = VoltageScale <= 0 ? 354.0 : VoltageScale;
        LatestMeasurementsLimit = Math.Clamp(LatestMeasurementsLimit, 10, 10000);
        Driver = DriverNames.Normalize(Driver);
        if (!Enum.IsDefined(Layout)) Layout = I2cLayout.I2c0;
        if (string.IsNullOrWhiteSpace(DatabasePath)) DatabasePath = "powermeter.db";
        return this;
    }
}
