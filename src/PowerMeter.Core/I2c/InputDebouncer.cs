namespace PowerMeter.Core.I2c;

/// <summary>
/// Программный антидребезг входных линий MCP23017.
/// Новое состояние линии публикуется только после того, как оно подтвердилось
/// заданным числом последовательных опросов. Линии, настроенные как выходы,
/// проходят без задержки — иначе подтверждение переключения реле запаздывало бы.
/// </summary>
public sealed class InputDebouncer
{
    /// <summary>Максимум линий в одном чипе MCP23017.</summary>
    public const int MaxLines = 16;

    /// <summary>Верхняя граница числа подтверждающих опросов.</summary>
    public const int MaxSamples = 10;

    private readonly ushort[] _pending = new ushort[MaxLines];

    private ushort _stable;
    private bool _primed;

    public InputDebouncer(int samples = 2)
    {
        Samples = Math.Clamp(samples, 1, MaxSamples);
    }

    /// <summary>Сколько одинаковых опросов подряд нужно для смены состояния линии. 1 = без фильтра.</summary>
    public int Samples { get; }

    /// <summary>Признак того, что фильтр получил хотя бы один отсчёт.</summary>
    public bool Primed => _primed;

    /// <summary>Последнее подтверждённое состояние входных линий.</summary>
    public ushort Stable => _stable;

    /// <summary>
    /// Фильтрует слово входов и возвращает подтверждённое состояние.
    /// Линии вне <paramref name="debounceMask"/> отражаются без задержки.
    /// </summary>
    /// <param name="raw">Сырое слово, прочитанное из чипа.</param>
    /// <param name="debounceMask">Маска линий, к которым применяется фильтр (обычно все входы).</param>
    public ushort Filter(ushort raw, ushort debounceMask)
    {
        if (!_primed)
        {
            // Первый отсчёт после старта публикуется сразу: иначе интерфейс
            // показывал бы нули, пока не наберётся полное окно подтверждения.
            _primed = true;
            _stable = (ushort)(raw & debounceMask);
            Array.Clear(_pending);
            return raw;
        }

        for (var line = 0; line < MaxLines; line++)
        {
            var mask = 1 << line;
            if ((debounceMask & mask) == 0)
                continue;

            var observed = (raw & mask) != 0;
            var confirmed = (_stable & mask) != 0;

            if (observed == confirmed)
            {
                _pending[line] = 0;
                continue;
            }

            if (++_pending[line] < Samples)
                continue;

            _stable = observed
                ? (ushort)(_stable | mask)
                : (ushort)(_stable & ~mask);
            _pending[line] = 0;
        }

        var passthrough = (ushort)(raw & ~debounceMask);
        return (ushort)(passthrough | _stable);
    }

    /// <summary>
    /// Сбрасывает накопленные отсчёты. Следующий вызов снова публикует состояние сразу —
    /// так делается после переинициализации чипа и после ошибки шины.
    /// </summary>
    public void Reset()
    {
        _primed = false;
        _stable = 0;
        Array.Clear(_pending);
    }
}
