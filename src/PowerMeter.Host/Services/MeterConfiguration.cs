using PowerMeter.Core.Abstractions;
using PowerMeter.Core.Models;
using PowerMeter.Core.State;
using PowerMeter.Hardware.I2c;

namespace PowerMeter.Host.Services;

/// <summary>
/// Единая точка чтения и изменения конфигурации: БД + применение к железу.
/// Фоновые сервисы сравнивают <see cref="Version"/>, чтобы понять, что пора перечитать каналы.
/// </summary>
public sealed class MeterConfiguration
{
    private readonly IConfigRepository _repository;
    private readonly BoardService _boards;
    private readonly AdcService _adc;
    private readonly MeterState _state;
    private readonly MeterSettings _bootstrap;
    private readonly ILogger<MeterConfiguration> _logger;

    private MeterSettings _settings;
    private IReadOnlyList<ChannelConfig> _channels = Array.Empty<ChannelConfig>();
    private IReadOnlyList<ChipConfig> _chips = Array.Empty<ChipConfig>();
    private IReadOnlyList<AdcBoardConfig> _adcBoards = Array.Empty<AdcBoardConfig>();
    private long _version;

    public MeterConfiguration(
        IConfigRepository repository,
        BoardService boards,
        AdcService adc,
        MeterState state,
        MeterSettings bootstrap,
        ILogger<MeterConfiguration> logger)
    {
        _repository = repository;
        _boards = boards;
        _adc = adc;
        _state = state;
        _bootstrap = bootstrap.Clone();
        _settings = bootstrap.Clone();
        _logger = logger;
    }

    public MeterSettings Settings => Volatile.Read(ref _settings);

    public IReadOnlyList<ChannelConfig> Channels => Volatile.Read(ref _channels);

    /// <summary>
    /// Конфигурация чипов из БД. Источник истины для настроек линий (подписи, маски),
    /// которые не зависят от текущего состояния шины и не должны отставать от опроса.
    /// </summary>
    public IReadOnlyList<ChipConfig> Chips => Volatile.Read(ref _chips);

    /// <summary>
    /// Конфигурация плат АЦП — ровно те платы, что нашлись при сканировании шины.
    /// Диапазон адресов из настроек задаёт только область поиска; платы, которых
    /// на шине нет, в конфигурации не появляются.
    /// </summary>
    public IReadOnlyList<AdcBoardConfig> AdcBoards => Volatile.Read(ref _adcBoards);

    public long Version => Interlocked.Read(ref _version);

    public async Task ReloadAsync(CancellationToken cancellationToken = default)
    {
        var settings = await _repository.GetSettingsAsync(cancellationToken);
        ApplyInfrastructureOverrides(settings);

        var channels = await _repository.GetChannelsAsync(cancellationToken);
        var chips = await _repository.GetChipsAsync(cancellationToken);
        var adcBoards = await _repository.GetAdcBoardsAsync(cancellationToken);

        Volatile.Write(ref _settings, settings);
        Volatile.Write(ref _channels, channels);
        Volatile.Write(ref _chips, chips);
        Volatile.Write(ref _adcBoards, adcBoards);
        Interlocked.Increment(ref _version);

        _boards.ApplyConfiguration(
            chips,
            settings.FirstBoardAddress,
            settings.ChipCount,
            settings.I2cEnabled,
            settings.InputDebounceSamples,
            settings.InputDebounceMs);

        _adc.ApplyConfiguration(
            adcBoards,
            settings.I2cEnabled && settings.AdcEnabled);

        _state.BumpConfigVersion();
    }

    /// <summary>
    /// Сканирует шину I2C и приводит список плат АЦП в соответствие с найденным:
    /// новые адреса получают конфигурацию по умолчанию, пропавшие удаляются.
    /// Вызывается при старте службы и по кнопке «Сканировать I2C» — так плата,
    /// подключённая на горячую, подхватывается без перезапуска.
    /// </summary>
    public async Task<IReadOnlyList<int>> SyncAdcBoardsAsync(CancellationToken cancellationToken = default)
    {
        var settings = Settings;

        if (!settings.I2cEnabled || !settings.AdcEnabled)
        {
            _logger.LogInformation("Сканирование АЦП пропущено: опрос I2C или АЦП выключен в настройках");
            return Array.Empty<int>();
        }

        var discovery = _adc.Discover(settings.AdcFirstAddress, settings.AdcCount);
        if (!discovery.Completed)
        {
            // Шина недоступна — оставляем конфигурацию как есть, иначе платы
            // пропали бы из настроек после каждого запуска без I2C.
            return Array.Empty<int>();
        }

        var found = discovery.Addresses;
        var saved = (await _repository.GetAdcBoardsAsync(cancellationToken)).ToList();

        // Не ответил ни один адрес, хотя платы настроены: вероятнее обрыв шлейфа
        // или пропавшее питание, чем одновременное удаление всех плат.
        // Сохраняем конфигурацию, чтобы настройки датчиков не потерялись.
        if (found.Count == 0 && saved.Count > 0)
        {
            _logger.LogWarning(
                "Сканирование АЦП не нашло ни одной платы; конфигурация из {Count} плат сохранена как есть",
                saved.Count);
            return found;
        }

        // Уже настроенная плата сохраняет параметры датчика: пересканирование
        // не должно сбрасывать R0, коэффициент B и подписи.
        var result = new List<AdcBoardConfig>(found.Count);
        foreach (var address in found)
        {
            var existing = saved.FirstOrDefault(board => board.Address == address);
            var config = existing?.Clone() ?? new AdcBoardConfig { Address = address };
            config.Normalize();
            result.Add(config);
        }

        // Сравниваем наборы адресов: и добавление, и удаление платы меняют список.
        var before = saved.Select(board => board.Address).OrderBy(address => address).ToArray();
        var after = result.Select(board => board.Address).OrderBy(address => address).ToArray();
        var changed = !before.SequenceEqual(after);

        if (changed)
        {
            await _repository.ReplaceAdcBoardsAsync(result, cancellationToken);
            _logger.LogInformation(
                "Конфигурация плат АЦП обновлена по сканированию: было {Before}, стало {After}",
                saved.Count,
                result.Count);
        }

        await ReloadAsync(cancellationToken);
        return found;
    }

    public async Task<MeterSettings> SaveSettingsAsync(MeterSettings settings, CancellationToken cancellationToken = default)
    {
        var normalized = settings.Clone().Normalize();
        normalized.DatabasePath = _settings.DatabasePath;

        _logger.LogInformation(
            "Сохранение настроек: источник {Source}, чипов {ChipCount}, порт Modbus {Port}",
            normalized.Source, normalized.ChipCount, normalized.ModbusPort);

        await _repository.SaveSettingsAsync(normalized, cancellationToken);
        await ReloadAsync(cancellationToken);
        return Settings;
    }

    public async Task<ChannelConfig> SaveChannelAsync(ChannelConfig channel, CancellationToken cancellationToken = default)
    {
        var saved = await _repository.SaveChannelAsync(channel, cancellationToken);
        await ReloadAsync(cancellationToken);
        return saved;
    }

    /// <summary>
    /// Сохраняет пачку каналов одной транзакцией: так добавление десятка каналов
    /// не перечитывает конфигурацию и не перезапускает опрос после каждого.
    /// </summary>
    public async Task<IReadOnlyList<ChannelConfig>> SaveChannelsAsync(
        IReadOnlyList<ChannelConfig> channels,
        CancellationToken cancellationToken = default)
    {
        if (channels.Count == 0)
            return Channels;

        var saved = await _repository.SaveChannelsAsync(channels, cancellationToken);
        await ReloadAsync(cancellationToken);

        _logger.LogInformation("Сохранено каналов: {Count}", saved.Count);
        return saved;
    }

    public async Task DeleteChannelAsync(int id, CancellationToken cancellationToken = default)
    {
        await _repository.DeleteChannelAsync(id, cancellationToken);
        _state.RemoveChannel(id);
        await ReloadAsync(cancellationToken);
    }

    public async Task<ChipConfig> SaveChipAsync(ChipConfig chip, CancellationToken cancellationToken = default)
    {
        await _repository.SaveChipAsync(chip, cancellationToken);
        await ReloadAsync(cancellationToken);
        return chip;
    }

    /// <summary>Сохраняет настройки одной платы АЦП и сразу применяет их к опросу.</summary>
    public async Task<AdcBoardConfig> SaveAdcBoardAsync(AdcBoardConfig board, CancellationToken cancellationToken = default)
    {
        var normalized = board.Clone();
        normalized.Normalize();

        await _repository.SaveAdcBoardAsync(normalized, cancellationToken);
        await ReloadAsync(cancellationToken);

        _logger.LogInformation(
            "Плата АЦП 0x{Address:X2}: сохранена (датчик {Sensor}, R0 {R0} Ом, B {Beta})",
            normalized.Address, normalized.Sensor, normalized.ReferenceOhm, normalized.Beta);

        return normalized;
    }

    /// <summary>
    /// Снимок конфигурации для файла экспорта.
    /// Пути к базе и драйверам не сохраняются: они привязаны к конкретной машине.
    /// </summary>
    public async Task<ConfigBundle> ExportAsync(CancellationToken cancellationToken = default)
    {
        var settings = (await _repository.GetSettingsAsync(cancellationToken)).Clone();
        settings.DatabasePath = string.Empty;
        settings.NodeExecutable = string.Empty;
        settings.DriverRoot = string.Empty;
        settings.BridgeScript = string.Empty;

        var chips = await _repository.GetChipsAsync(cancellationToken);
        var channels = await _repository.GetChannelsAsync(cancellationToken);
        var adcBoards = await _repository.GetAdcBoardsAsync(cancellationToken);

        return new ConfigBundle
        {
            ExportedAt = DateTimeOffset.UtcNow,
            DeviceName = settings.DeviceName,
            Settings = settings,
            Chips = chips.ToList(),
            Channels = channels.ToList(),
            AdcBoards = adcBoards.ToList()
        };
    }

    /// <summary>
    /// Заменяет настройки, чипы и каналы данными из файла.
    /// Пути к базе, драйверам и node остаются локальными — из файла они не применяются.
    /// </summary>
    public async Task<ConfigBundle> ImportAsync(ConfigBundle bundle, CancellationToken cancellationToken = default)
    {
        var settings = (bundle.Settings ?? Settings).Clone().Normalize();
        settings.DatabasePath = _bootstrap.DatabasePath;
        settings.NodeExecutable = _bootstrap.NodeExecutable;
        settings.DriverRoot = _bootstrap.DriverRoot;
        settings.BridgeScript = string.IsNullOrWhiteSpace(_bootstrap.BridgeScript)
            ? settings.BridgeScript
            : _bootstrap.BridgeScript;

        var chips = bundle.Chips.Select(chip =>
        {
            var clone = chip.Clone();
            // Подписи линий из файла могут быть короче 16 или длиннее предела — приводим к норме.
            clone.NormalizeLabels();
            return clone;
        }).ToList();
        var channels = bundle.Channels.Select(channel => channel.Clone().Normalize()).ToList();

        List<AdcBoardConfig>? adcBoards = null;
        if (bundle.AdcBoards is { } source)
        {
            adcBoards = source.Select(board =>
            {
                var clone = board.Clone();
                clone.Normalize();
                return clone;
            }).ToList();
        }

        await _repository.ReplaceAllAsync(settings, chips, channels, adcBoards, cancellationToken);

        // Последние измерения удалённых каналов не должны остаться в кэше и Modbus.
        _state.ClearChannels();
        await ReloadAsync(cancellationToken);

        _logger.LogInformation(
            "Импорт конфигурации: чипов {ChipCount}, каналов {ChannelCount}, источник {Source}",
            chips.Count, channels.Count, settings.Source);

        return await ExportAsync(cancellationToken);
    }

    /// <summary>Пути и номер шины задаются приложением, а не веб-интерфейсом.</summary>
    private void ApplyInfrastructureOverrides(MeterSettings settings)
    {
        settings.DatabasePath = _bootstrap.DatabasePath;
        settings.NodeExecutable = _bootstrap.NodeExecutable;
        settings.DriverRoot = _bootstrap.DriverRoot;

        if (!string.IsNullOrWhiteSpace(_bootstrap.BridgeScript))
            settings.BridgeScript = _bootstrap.BridgeScript;
    }
}
