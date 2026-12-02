namespace PowerMeter.Core.Diagnostics;

/// <summary>Уровень записи журнала. Совпадает по смыслу с Microsoft.Extensions.Logging.LogLevel.</summary>
public enum ErrorLogLevel
{
    Trace = 0,
    Debug = 1,
    Information = 2,
    Warning = 3,
    Error = 4,
    Critical = 5
}

/// <summary>Одна запись журнала ошибок.</summary>
public sealed record ErrorLogEntry(
    DateTimeOffset Timestamp,
    ErrorLogLevel Level,
    string Category,
    string Message,
    string? Exception);

/// <summary>
/// Кольцевой буфер последних предупреждений и ошибок.
/// Живёт в памяти: журнал нужен для быстрой диагностики с веб-страницы,
/// историю за длительный срок хранит системный journald.
/// </summary>
public sealed class ErrorLogStore
{
    public const int DefaultCapacity = 500;

    private readonly object _sync = new();
    private readonly Queue<ErrorLogEntry> _entries;
    private readonly int _capacity;
    private long _totalWritten;
    private long _dropped;

    public ErrorLogStore(int capacity = DefaultCapacity)
    {
        _capacity = Math.Clamp(capacity, 10, 10_000);
        _entries = new Queue<ErrorLogEntry>(_capacity);
    }

    public int Capacity => _capacity;

    /// <summary>Сколько всего записей принято с момента старта (включая вытесненные).</summary>
    public long TotalWritten => Interlocked.Read(ref _totalWritten);

    /// <summary>Сколько записей вытеснено из буфера.</summary>
    public long Dropped => Interlocked.Read(ref _dropped);

    public int Count
    {
        get
        {
            lock (_sync)
            {
                return _entries.Count;
            }
        }
    }

    public void Add(ErrorLogEntry entry)
    {
        lock (_sync)
        {
            if (_entries.Count >= _capacity)
            {
                _entries.Dequeue();
                Interlocked.Increment(ref _dropped);
            }

            _entries.Enqueue(entry);
        }

        Interlocked.Increment(ref _totalWritten);
    }

    public void Add(ErrorLogLevel level, string category, string message, string? exception = null) =>
        Add(new ErrorLogEntry(DateTimeOffset.UtcNow, level, category, message, exception));

    /// <summary>Последние записи в порядке поступления (старые первыми).</summary>
    public IReadOnlyList<ErrorLogEntry> Snapshot(int limit = 200)
    {
        lock (_sync)
        {
            var take = Math.Clamp(limit, 1, _capacity);
            if (_entries.Count <= take)
                return _entries.ToArray();

            return _entries.Skip(_entries.Count - take).ToArray();
        }
    }

    public void Clear()
    {
        lock (_sync)
        {
            _entries.Clear();
        }
    }
}
