using System.Globalization;
using System.Text.RegularExpressions;

namespace PowerMeter.Core.Diagnostics;

/// <summary>
/// Разбор вывода <c>pinctrl get</c> и <c>raspi-gpio get</c>.
/// </summary>
/// <remarks>
/// Формат <c>pinctrl get</c>: <c>17: op -- -- | lo // GPIO17 = output</c>,
/// где после режима идут флаги (pull, drive), затем уровень и комментарий.
/// У raspi-gpio формат другой: <c>GPIO 17: level=0 fsel=1 func=OUTPUT</c>.
/// </remarks>
public static class PinctrlOutputParser
{
    private static readonly Regex PinctrlLine = new(
        @"^\s*(?<pin>\d+):\s+(?<func>\S+)\s+(?<flags>[^|]*)\|\s*(?<level>\S+)\s*(?://\s*(?<comment>.*))?$",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly Regex RaspiGpioLine = new(
        @"^\s*GPIO\s+(?<pin>\d+):\s+level=(?<level>\d).*?func=(?<func>\w+)",
        RegexOptions.Compiled | RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);

    public static List<GpioPinState> Parse(string? output)
    {
        var pins = new List<GpioPinState>();
        if (string.IsNullOrWhiteSpace(output))
            return pins;

        foreach (var raw in output.Split('\n'))
        {
            var line = raw.TrimEnd('\r');
            if (line.Length == 0)
                continue;

            var match = PinctrlLine.Match(line);
            if (match.Success)
            {
                var flags = match.Groups["flags"].Value
                    .Split(' ', StringSplitOptions.RemoveEmptyEntries);

                pins.Add(new GpioPinState(
                    int.Parse(match.Groups["pin"].Value, CultureInfo.InvariantCulture),
                    match.Groups["func"].Value,
                    flags.Length > 0 ? flags[0] : "—",
                    flags.Length > 1 ? flags[1] : "—",
                    match.Groups["level"].Value,
                    match.Groups["comment"].Value.Trim()));
                continue;
            }

            var raspi = RaspiGpioLine.Match(line);
            if (raspi.Success)
            {
                pins.Add(new GpioPinState(
                    int.Parse(raspi.Groups["pin"].Value, CultureInfo.InvariantCulture),
                    NormalizeFunction(raspi.Groups["func"].Value),
                    "—",
                    "—",
                    raspi.Groups["level"].Value == "1" ? "hi" : "lo",
                    string.Empty));
            }
        }

        return pins;
    }

    private static string NormalizeFunction(string function) => function.Trim().ToUpperInvariant() switch
    {
        "INPUT" => "ip",
        "OUTPUT" => "op",
        var other => other.ToLowerInvariant()
    };
}
