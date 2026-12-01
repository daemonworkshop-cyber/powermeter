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

builder.Services.ConfigureHttpJsonOptions(options =>
{
    options.SerializerOptions.Converters.Add(new JsonStringEnumConverter());
});

builder.Services.AddSingleton(_ => new SqliteConfigRepository(bootstrap.DatabasePath, bootstrap));
builder.Services.AddSingleton<IConfigRepository>(sp => sp.GetRequiredService<SqliteConfigRepository>());
builder.Services.AddSingleton<IMeasurementRepository>(_ => new SqliteMeasurementRepository(bootstrap.DatabasePath));
builder.Services.AddSingleton<IPublisher, NullPublisher>();

builder.Services.AddSingleton<II2cBus>(_ => new SystemDeviceI2cBus(bootstrap.I2cBusId));
builder.Services.AddSingleton<BoardService>();

builder.Services.AddSingleton<NodeMeasurementSource>();
builder.Services.AddSingleton<SimulatedMeasurementSource>();
builder.Services.AddSingleton<MeasurementSourceProvider>();

builder.Services.AddSingleton(sp => new MeterConfiguration(
    sp.GetRequiredService<IConfigRepository>(),
    sp.GetRequiredService<BoardService>(),
    sp.GetRequiredService<MeterState>(),
    bootstrap,
    sp.GetRequiredService<ILogger<MeterConfiguration>>()));

builder.Services.AddSingleton<MeasurementQueue>();
builder.Services.AddSingleton<GpioDiagnosticsService>();

builder.Services.AddHostedService<StorageInitializerService>();
builder.Services.AddHostedService<BoardPollingService>();
builder.Services.AddHostedService<MeasurementScheduler>();
builder.Services.AddHostedService<MeasurementWriterService>();
builder.Services.AddHostedService<ModbusTcpService>();

var app = builder.Build();

app.UseDefaultFiles();
app.UseStaticFiles();

app.MapStatusEndpoints();
app.MapRelayEndpoints();
app.MapChannelEndpoints();
app.MapMeasurementEndpoints();
app.MapSettingsEndpoints();
app.MapConfigEndpoints();
app.MapDiagnosticsEndpoints();

app.Run();
