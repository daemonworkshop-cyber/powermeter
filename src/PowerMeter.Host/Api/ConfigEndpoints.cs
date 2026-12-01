using System.Text.Json;
using System.Text.Json.Serialization;
using PowerMeter.Core.Models;
using PowerMeter.Host.Services;

namespace PowerMeter.Host.Api;

/// <summary>Экспорт и восстановление конфигурации одним JSON-файлом.</summary>
public static class ConfigEndpoints
{
    private static readonly JsonSerializerOptions FileOptions = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() }
    };

    public static IEndpointRouteBuilder MapConfigEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/config/export", async (
            MeterConfiguration configuration,
            bool? download,
            CancellationToken cancellationToken) =>
        {
            var bundle = await configuration.ExportAsync(cancellationToken);

            if (download == false)
                return Results.Ok(bundle);

            var json = JsonSerializer.SerializeToUtf8Bytes(bundle, FileOptions);
            var fileName = $"powermeter-config-{DateTime.Now:yyyyMMdd-HHmmss}.json";
            return Results.File(json, "application/json", fileName);
        });

        app.MapPost("/api/config/import", async (
            HttpRequest request,
            MeterConfiguration configuration,
            CancellationToken cancellationToken) =>
        {
            string body;
            using (var reader = new StreamReader(request.Body))
                body = await reader.ReadToEndAsync(cancellationToken);

            if (string.IsNullOrWhiteSpace(body))
                return Results.BadRequest(new { error = "Тело запроса пустое: передайте JSON конфигурации." });

            JsonDocument document;
            try
            {
                document = JsonDocument.Parse(body);
            }
            catch (JsonException)
            {
                return Results.BadRequest(new { error = "Файл не является корректным JSON." });
            }

            using (document)
            {
                if (document.RootElement.ValueKind != JsonValueKind.Object)
                    return Results.BadRequest(new { error = "Ожидался JSON-объект с конфигурацией." });

                if (document.RootElement.TryGetProperty("PiPowerMeterConfig", out _))
                {
                    return Results.BadRequest(new
                    {
                        error = "Это конфигурация старого PiPowerMeter (PiPowerMeterConfig / Circuits). " +
                                "Её схема не совместима с новой: перенесите каналы вручную " +
                                "или используйте файл, сохранённый кнопкой «Скачать файл»."
                    });
                }
            }

            ConfigBundle? bundle;
            try
            {
                bundle = JsonSerializer.Deserialize<ConfigBundle>(body, FileOptions);
            }
            catch (JsonException exception)
            {
                return Results.BadRequest(new { error = "Не удалось разобрать конфигурацию: " + exception.Message });
            }

            if (bundle is null)
                return Results.BadRequest(new { error = "Пустая конфигурация." });

            var errors = bundle.Validate();
            if (errors.Count > 0)
                return Results.BadRequest(new { error = string.Join(" ", errors) });

            var applied = await configuration.ImportAsync(bundle, cancellationToken);

            return Results.Ok(new
            {
                message = "Конфигурация применена",
                deviceName = applied.DeviceName,
                chips = applied.Chips.Count,
                channels = applied.Channels.Count
            });
        });

        return app;
    }
}
