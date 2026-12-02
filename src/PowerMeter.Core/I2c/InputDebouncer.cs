namespace PowerMeter.Core.I2c;

/// <summary>
/// Программный антидребезг входных линий MCP23017.
///
/// Новое состояние линии публикуется только когда выполнены оба условия:
/// набрано нужное число последовательных опросов И смена держится не меньше
/// заданного времени. Одно только число отсчётов не спасает при редком опросе:
/// при периоде 1 с выброс длиной 100 мс может попасть в два соседних опроса
/// подряд, а при частом опросе одиночный отсчёт легко проходит фильтр.
///
/// Линии, настроенные как выходы, проходят без задержки — иначе подтверждение
/// переключения реле запаздывало бы на окно фильтра.
/// </summary>
public sealed class InputDebouncer
{
    /// <summary>Максимум линий в одном чипе MCP23017.</summary>
    public const int MaxLines = 16;

    /// <summary>Верхняя граница числа подтверждающих опросов.</summary>
    public const int MaxSamples = 10;

    /// <summary>Верхняя граница времени стабильности.</summary>
    public const int MaxStabilityMs = 5000;

    private readonly TimeProvider _time;

    // Наблюдаемое «новое» значение линии и с какого момента оно держится.
    private readonly ushort[] _candidate = new ushort[MaxLines];
    private readonly long[] _candidateSince = new long[MaxLines];
    private readonly int[] _candidateCount = new int[MaxLines];

    private ushort _stable;
    private bool _primed;

    public InputDebouncer(int samples = 2, int stabilityMs = 250, TimeProvider? time = null)
    {
        Samples = Math.Clamp(samples, 1, MaxSamples);
        StabilityMs = Math.Clamp(stabilityMs, 0, MaxStabilityMs);
        _time = time ?? TimeProvider.System;
    }

    /// <summary>Сколько одинаковых опросов подряд нужно для смены состояния линии.</summary>
    public int Samples { get; }

    /// <summary>Минимальное время, которое смена должна продержаться.</summary>
    public int StabilityMs { get; }

    /// <summary>Признак того, что фильтр получил хотя бы один отсчёт.</summary>
    public bool Primed => _primed;

    /// <summary>Последнее подтверждённое состояние входных линий.</summary>
    public ushort Stable => _stable;

    /// <summary>
    /// Фильтрует слово входов и возвращает подтверждённое состояние.
    /// Линии вне <paramref name="debounceMask"/> отражаются без задержки.
    /// </summary>
    public ushort Filter(ushort raw, ushort debounceMask)
    {
        var now = _time.GetTimestamp();

        if (!_primed)
        {
            // Самый первый отсчёт после старта публикуется сразу: иначе интерфейс
            // показывал бы нули, пока не наберётся полное окно подтверждения.
            _primed = true;
            _stable = (ushort)(raw & debounceMask);
            ClearCandidates();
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
                // Линия вернулась к подтверждённому состоянию — накопление сбрасываем.
                _candidateCount[line] = 0;
                continue;
            }

            if (_candidateCount[line] == 0)
            {
                _candidateSince[line] = now;
                _candidate[line] = observed ? (ushort)1 : (ushort)0;
                _candidateCount[line] = 1;
            }
            else
            {
                _candidateCount[line]++;
            }

            if (_candidateCount[line] < Samples)
                continue;

            if (StabilityMs > 0)
            {
                var elapsedMs = _time.GetElapsedTime(_candidateSince[line], now).TotalMilliseconds;
                if (elapsedMs < StabilityMs)
                    continue;
            }

            _stable = observed
                ? (ushort)(_stable | mask)
                : (ushort)(_stable & ~mask);
            _candidateCount[line] = 0;
        }

        var passthrough = (ushort)(raw & ~debounceMask);
        return (ushort)(passthrough | _stable);
    }

    /// <summary>
    /// Полный сброс: следующее чтение публикуется сразу, без окна подтверждения.
    /// Применяется при первом запуске и после долгой потери связи.
    /// </summary>
    public void Reset()
    {
        _primed = false;
        _stable = 0;
        ClearCandidates();
    }

    /// <summary>
    /// Сброс накопленных отсчётов, но с сохранением подтверждённого состояния.
    /// Нужен при переинициализации чипа: защёлки сбрасываются, а показывать
    /// заведомо неверные нули до первого подтверждения нельзя.
    /// </summary>
    public void ResetCandidates()
    {
        ClearCandidates();
    }

    private void ClearCandidates()
    {
        Array.Clear(_candidate);
        Array.Clear(_candidateSince);
        Array.Clear(_candidateCount);
    }
}
