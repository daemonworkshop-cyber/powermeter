using System.Text.Json.Serialization;
using PowerMeter.Core.Abstractions;
using PowerMeter.Core.Models;
using PowerMeter.Core.State;
using PowerMeter.Hardware.I2c;
using PowerMeter.Hardware.Node;
using PowerMeter.Host.Api;
using PowerMeter.Host.Services;
using PowerMeter.Storage;

var builder = WebApplication.CreateBuilder(args);

var bootstrap = builder.Configuration.GetSection("Meter").Get<MeterSettings>() ?? new MeterSettings();
bootstrap.DatabasePath = Path.IsPathRooted(bootstrap.DatabasePath)
    ? bootstrap.DatabasePath
    : Path.Combine(builder.Environment.ContentRootPath, bootstrap.DatabasePath);
bootstrap.Normalize();

builder.WebHost.UseUrls(builder.Configuration["Web:Urls"] ?? "http://0.0.0.0:8080");

builder.Services.AddSingleton<MeterState>();

// Журнал предупреждений и ошибок для страницы /logs.html.
var errorLogStore = new PowerMeter.Core.Diagnostics.ErrorLogStore();
builder.Services.AddSingleton(errorLogStore);
builder.Logging.AddProvider(new ErrorLogLoggerProvider(errorLogStore));

builder.Services.ConfigureHttpJsonOptions(options =>
{
    options.SerializerOptions.Converters.Add(new JsonStringEnumConverter());
});

builder.Services.AddSingleton(_ => new SqliteConfigRepository(bootstrap.DatabasePath, bootstrap));
builder.Services.AddSingleton<IConfigRepository>(sp => sp.GetRequiredService<SqliteConfigRepository>());
builder.Services.AddSingleton<IMeasurementRepository>(_ => new SqliteMeasurementRepository(bootstrap.DatabasePath));
builder.Services.AddSingleton<IPublisher, NullPublisher>();

builder.Services.AddSingleton<II2cBus>(sp => CreateI2cBus(
    bootstrap,
    sp.GetRequiredService<ILoggerFactory>().CreateLogger("PowerMeter.Hardware.I2c")));

// Один семафор шины на всех: платы реле и платы АЦП не могут опрашиваться одновременно.
builder.Services.AddSingleton<I2cBusLock>();
builder.Services.AddSingleton<BoardService>();
builder.Services.AddSingleton<AdcService>();

builder.Services.AddSingleton<NodeMeasurementSource>();
builder.Services.AddSingleton<SimulatedMeasurementSource>();
builder.Services.AddSingleton<MeasurementSourceProvider>();

builder.Services.AddSingleton(sp => new MeterConfiguration(
    sp.GetRequiredService<IConfigRepository>(),
    sp.GetRequiredService<BoardService>(),
    sp.GetRequiredService<AdcService>(),
    sp.GetRequiredService<MeterState>(),
    bootstrap,
    sp.GetRequiredService<ILogger<MeterConfiguration>>()));

builder.Services.AddSingleton<MeasurementQueue>();
builder.Services.AddSingleton<GpioDiagnosticsService>();

builder.Services.AddHostedService<StorageInitializerService>();
builder.Services.AddHostedService<BoardPollingService>();
builder.Services.AddHostedService<AdcPollingService>();
builder.Services.AddHostedService<MeasurementScheduler>();
builder.Services.AddHostedService<MeasurementWriterService>();
builder.Services.AddHostedService<ModbusTcpService>();

var app = builder.Build();

app.UseDefaultFiles();
app.UseStaticFiles();

app.MapStatusEndpoints();
app.MapRelayEndpoints();
app.MapAdcEndpoints();
app.MapChannelEndpoints();
app.MapMeasurementEndpoints();
app.MapSettingsEndpoints();
app.MapConfigEndpoints();
app.MapDiagnosticsEndpoints();
app.MapLogEndpoints();

app.Run();

/// <summary>
/// Выбирает шину I2C: явный номер из настроек либо автоопределение по ответу
/// платы расширения. Авто нужно потому, что нумерация <c>/dev/i2c-*</c>
/// зависит от ядра и набора overlay, даже для одной и той же физической шины.
/// </summary>
static II2cBus CreateI2cBus(MeterSettings settings, ILogger logger)
{
    var available = SystemDeviceI2cBus.ListBuses();
    var availableText = available.Count == 0 ? "нет" : string.Join(", ", available);

    if (settings.I2cBusId >= 0)
    {
        logger.LogInformation(
            "I2C: шина {BusId} задана в настройках; доступны: {Available}",
            settings.I2cBusId, availableText);
        return new SystemDeviceI2cBus(settings.I2cBusId);
    }

    var found = SystemDeviceI2cBus.FindBus(settings.FirstBoardAddress, available);

    if (found is { } busId)
    {
        logger.LogInformation(
            "I2C: автоопределение выбрало шину {BusId} (устройство 0x{Address:X2} отвечает); доступны: {Available}",
            busId, settings.FirstBoardAddress, availableText);
        return new SystemDeviceI2cBus(busId);
    }

    var fallback = available.Count > 0 ? available[0] : 1;
    logger.LogWarning(
        "I2C: автоопределение не нашло шину с устройством 0x{Address:X2}; доступны: {Available}. " +
        "Использую шину {BusId}, платы будут offline до восстановления связи.",
        settings.FirstBoardAddress, availableText, fallback);
    return new SystemDeviceI2cBus(fallback);
}
