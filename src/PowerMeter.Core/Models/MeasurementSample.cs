namespace PowerMeter.Core.Models;

/// <summary>
/// Одно измерение канала в физических единицах.
/// </summary>
public sealed record MeasurementSample(
    int ChannelId,
    double Voltage,
    double Current,
    double ActivePower,
    double ReactivePower,
    double PowerFactor,
    double Frequency,
    DateTimeOffset Timestamp)
{
    public static MeasurementSample Empty(int channelId) =>
        new(channelId, 0, 0, 0, 0, 1, 0, DateTimeOffset.UtcNow);
}
