using System.Diagnostics;
using PowerMeter.Core.Diagnostics;

namespace PowerMeter.Host.Services;

/// <summary>Снимок состояния GPIO Raspberry Pi.</summary>
public sealed record GpioSnapshot(
    bool Available,
    string? Source,
    string? Error,
    DateTimeOffset CapturedAt,
    IReadOnlyList<GpioPinState> Pins);

/// <summary>
/// Читает состояние линий GPIO вызовом <c>pinctrl get</c> (запасной вариант — <c>raspi-gpio get</c>).
/// Только чтение: режимы и уровни линий не меняются.
/// </summary>
public sealed class GpioDiagnosticsService
{
    private const int TimeoutMs = 3000;

    private static readonly (string Command, string Arguments)[] Sources =
    {
        ("pinctrl", "get"),
        ("raspi-gpio", "get")
    };

    private readonly ILogger<GpioDiagnosticsService> _logger;

    public GpioDiagnosticsService(ILogger<GpioDiagnosticsService> logger) => _logger = logger;

    public GpioSnapshot Read()
    {
        if (!OperatingSystem.IsLinux())
        {
            return new GpioSnapshot(
                false,
                null,
                "Диагностика GPIO доступна только на Raspberry Pi (Linux).",
                DateTimeOffset.UtcNow,
                Array.Empty<GpioPinState>());
        }

        var errors = new List<string>();

        foreach (var (command, arguments) in Sources)
        {
            var output = TryRun(command, arguments);
            if (output is null)
            {
                errors.Add($"{command}: нет ответа или команда не найдена");
                continue;
            }

            var pins = PinctrlOutputParser.Parse(output);
            if (pins.Count == 0)
            {
                errors.Add($"{command}: пустой вывод");
                continue;
            }

            return new GpioSnapshot(true, command, null, DateTimeOffset.UtcNow, pins);
        }

        return new GpioSnapshot(
            false,
            null,
            string.Join("; ", errors),
            DateTimeOffset.UtcNow,
            Array.Empty<GpioPinState>());
    }

    private string? TryRun(string command, string arguments)
    {
        try
        {
            var info = new ProcessStartInfo(command, arguments)
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };

            using var process = Process.Start(info);
            if (process is null)
                return null;

            // Вывод утилиты — несколько десятков строк, буфер не переполнится,
            // поэтому ждём завершения и только потом читаем.
            if (!process.WaitForExit(TimeoutMs))
            {
                try
                {
                    process.Kill(entireProcessTree: true);
                }
                catch (InvalidOperationException)
                {
                    // Процесс уже завершился — ничего не делаем.
                }

                _logger.LogWarning("Команда {Command} {Arguments} не ответила за {Timeout} мс", command, arguments, TimeoutMs);
                return null;
            }

            var output = process.StandardOutput.ReadToEnd();
            var error = process.StandardError.ReadToEnd();

            if (process.ExitCode != 0)
            {
                _logger.LogWarning(
                    "Команда {Command} {Arguments} завершилась с кодом {Code}: {Error}",
                    command,
                    arguments,
                    process.ExitCode,
                    error.Trim());
                return null;
            }

            return output;
        }
        catch (Exception exception)
        {
            _logger.LogDebug(exception, "Не удалось запустить {Command}", command);
            return null;
        }
    }
}
