namespace PowerMeter.Core.Diagnostics;

/// <summary>
/// Состояние одной линии GPIO Raspberry Pi, полученное из системной утилиты.
/// </summary>
public sealed record GpioPinState(
    int Bcm,
    string Function,
    string Pull,
    string Drive,
    string Level,
    string Comment)
{
    public bool IsHigh => string.Equals(Level, "hi", StringComparison.OrdinalIgnoreCase);

    public bool IsLow => string.Equals(Level, "lo", StringComparison.OrdinalIgnoreCase);

    public string ModeText => DescribeMode(Function);

    public static string DescribeMode(string? function) => function?.Trim().ToLowerInvariant() switch
    {
        "op" => "выход",
        "ip" => "вход",
        "a0" => "ALT0",
        "a1" => "ALT1",
        "a2" => "ALT2",
        "a3" => "ALT3",
        "a4" => "ALT4",
        "a5" => "ALT5",
        null or "" => "—",
        var other => other!.ToUpperInvariant()
    };
}
