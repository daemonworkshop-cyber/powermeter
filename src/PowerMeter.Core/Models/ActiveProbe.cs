namespace PowerMeter.Core.Models;

/// <summary>
/// Текущий (или последний) опрос канала измерителем. Планировщик отмечает начало
/// чтения и его завершение, поэтому UI видит, какой канал измеряется прямо сейчас
/// и сколько времени занимает одно чтение.
/// </summary>
public sealed record ActiveProbe(
    int ChannelId,
    string Name,
    int Board,
    int CurrentChannel,
    bool IsReading,
    bool? Ok,
    double ElapsedMs,
    DateTimeOffset UpdatedAt);
