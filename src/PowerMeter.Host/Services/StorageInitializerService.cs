using PowerMeter.Core.Abstractions;

namespace PowerMeter.Host.Services;

/// <summary>Инициализирует БД и загружает конфигурацию до запуска опроса.</summary>
public sealed class StorageInitializerService : IHostedService
{
    private readonly IConfigRepository _configRepository;
    private readonly IMeasurementRepository _measurementRepository;
    private readonly MeterConfiguration _configuration;
    private readonly ILogger<StorageInitializerService> _logger;

    public StorageInitializerService(
        IConfigRepository configRepository,
        IMeasurementRepository measurementRepository,
        MeterConfiguration configuration,
        ILogger<StorageInitializerService> logger)
    {
        _configRepository = configRepository;
        _measurementRepository = measurementRepository;
        _configuration = configuration;
        _logger = logger;
    }

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        await _configRepository.InitializeAsync(cancellationToken);
        await _measurementRepository.InitializeAsync(cancellationToken);
        await _configuration.ReloadAsync(cancellationToken);

        // Сканируем шину при запуске: в конфигурации остаются только реально
        // отвечающие платы АЦП, фантомные адреса не занимают цикл опроса.
        var adcFound = await _configuration.SyncAdcBoardsAsync(cancellationToken);

        _logger.LogInformation(
            "Хранилище готово: каналов {Channels}, плат {Chips}, плат АЦП {AdcBoards} (найдено {Found})",
            _configuration.Channels.Count,
            _configuration.Settings.ChipCount,
            _configuration.AdcBoards.Count,
            adcFound.Count);
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
