using System.Globalization;
using System.Text.Json;
using PowerMeter.Core.Models;

namespace PowerMeter.Hardware.Node;

public enum NodeMessageType
{
    Unknown,
    Ready,
    Data,
    Error,
    Stopped
}

/// <summary>Разобранное сообщение Node-моста.</summary>
public sealed record NodeMessage(
    NodeMessageType Type,
    int? ChannelId,
    bool Ok,
    double Voltage,
    double Current,
    double ActivePower,
    double ReactivePower,
    double PowerFactor,
    double Frequency,
    DateTimeOffset? Timestamp,
    string? Message,
    string? Driver,
    string? DriverVersion,
    string? HardwareVersion)
{
    public MeasurementSample? ToSample()
    {
        if (Type != NodeMessageType.Data || !Ok || ChannelId is not int channelId)
            return null;

        return new MeasurementSample(
            channelId,
            Voltage,
            Current,
            ActivePower,
            ReactivePower,
            PowerFactor,
            Frequency,
            Timestamp ?? DateTimeOffset.UtcNow);
    }

    /// <summary>Разбирает одну строку протокола. Ошибка разбора не бросает исключение.</summary>
    public static bool TryParse(string line, out NodeMessage message, out string? error)
    {
        message = null!;
        error = null;

        if (string.IsNullOrWhiteSpace(line))
        {
            error = "Пустая строка";
            return false;
        }

        try
        {
            using var document = JsonDocument.Parse(line);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                error = "Ожидался JSON-объект";
                return false;
            }

            var type = GetString(root, "type")?.ToLowerInvariant() switch
            {
                "ready" => NodeMessageType.Ready,
                "data" => NodeMessageType.Data,
                "error" => NodeMessageType.Error,
                "stopped" => NodeMessageType.Stopped,
                _ => NodeMessageType.Unknown
            };

            DateTimeOffset? timestamp = null;
            var timestampText = GetString(root, "ts");
            if (timestampText is not null &&
                DateTimeOffset.TryParse(
                    timestampText,
                    CultureInfo.InvariantCulture,
                    DateTimeStyles.RoundtripKind,
                    out var parsed))
            {
                timestamp = parsed;
            }

            message = new NodeMessage(
                type,
                GetInt(root, "channelId"),
                GetBool(root, "ok"),
                GetDouble(root, "v"),
                GetDouble(root, "i"),
                GetDouble(root, "p"),
                GetDouble(root, "q"),
                GetDouble(root, "pf"),
                GetDouble(root, "f"),
                timestamp,
                GetString(root, "message") ?? GetString(root, "error"),
                GetString(root, "driver"),
                GetString(root, "driverVersion"),
                GetString(root, "hardwareVersion"));

            return true;
        }
        catch (JsonException exception)
        {
            error = "Некорректный JSON: " + exception.Message;
            return false;
        }
    }

    private static string? GetString(JsonElement root, string name) =>
        root.TryGetProperty(name, out var element) && element.ValueKind == JsonValueKind.String
            ? element.GetString()
            : null;

    private static double GetDouble(JsonElement root, string name) =>
        root.TryGetProperty(name, out var element) &&
        element.ValueKind == JsonValueKind.Number &&
        element.TryGetDouble(out var value)
            ? value
            : 0;

    private static int? GetInt(JsonElement root, string name) =>
        root.TryGetProperty(name, out var element) &&
        element.ValueKind == JsonValueKind.Number &&
        element.TryGetInt32(out var value)
            ? value
            : null;

    private static bool GetBool(JsonElement root, string name) =>
        root.TryGetProperty(name, out var element) && element.ValueKind == JsonValueKind.True;
}
