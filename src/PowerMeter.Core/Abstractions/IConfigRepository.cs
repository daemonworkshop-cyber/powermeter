using PowerMeter.Core.Models;

namespace PowerMeter.Core.Abstractions;

public interface IConfigRepository
{
    Task InitializeAsync(CancellationToken cancellationToken = default);

    Task<MeterSettings> GetSettingsAsync(CancellationToken cancellationToken = default);

    Task SaveSettingsAsync(MeterSettings settings, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<ChannelConfig>> GetChannelsAsync(CancellationToken cancellationToken = default);

    Task<ChannelConfig> SaveChannelAsync(ChannelConfig channel, CancellationToken cancellationToken = default);

    /// <summary>
    /// Сохраняет несколько каналов одной транзакцией. Новые каналы получают Id,
    /// существующие обновляются по Id. Каналы, которых нет в списке, не удаляются.
    /// </summary>
    Task<IReadOnlyList<ChannelConfig>> SaveChannelsAsync(
        IReadOnlyList<ChannelConfig> channels,
        CancellationToken cancellationToken = default);

    Task DeleteChannelAsync(int id, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<ChipConfig>> GetChipsAsync(CancellationToken cancellationToken = default);

    Task SaveChipAsync(ChipConfig chip, CancellationToken cancellationToken = default);

    Task SaveChipOutputAsync(int address, ushort outputState, CancellationToken cancellationToken = default);

    /// <summary>Конфигурация плат АЦП (MCP3424, датчики температуры).</summary>
    Task<IReadOnlyList<AdcBoardConfig>> GetAdcBoardsAsync(CancellationToken cancellationToken = default);

    Task SaveAdcBoardAsync(AdcBoardConfig board, CancellationToken cancellationToken = default);

    /// <summary>Сохраняет несколько плат АЦП одной транзакцией (массовая правка из настроек).</summary>
    Task<IReadOnlyList<AdcBoardConfig>> SaveAdcBoardsAsync(
        IReadOnlyList<AdcBoardConfig> boards,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Заменяет список плат АЦП целиком. Используется сканированием шины:
    /// платы, которых на шине нет, удаляются из конфигурации, а не остаются фантомами.
    /// </summary>
    Task ReplaceAdcBoardsAsync(
        IReadOnlyList<AdcBoardConfig> boards,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Заменяет настройки, чипы и каналы одной транзакцией — используется импортом конфигурации.
    /// История измерений не затрагивается: каналы с совпадающими Id сохраняют свои записи.
    /// Платы АЦП заменяются, только если список передан.
    /// </summary>
    Task ReplaceAllAsync(
        MeterSettings settings,
        IReadOnlyList<ChipConfig> chips,
        IReadOnlyList<ChannelConfig> channels,
        IReadOnlyList<AdcBoardConfig>? adcBoards = null,
        CancellationToken cancellationToken = default);

    /// <summary>Фиксирует фактическое состояние линии реле (журнал Relays).</summary>
    Task SaveRelayStateAsync(
        int address,
        int pin,
        bool state,
        DateTimeOffset updatedAt,
        CancellationToken cancellationToken = default);
}
