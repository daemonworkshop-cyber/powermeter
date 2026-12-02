using PowerMeter.Core.Diagnostics;

namespace PowerMeter.Host.Services;

/// <summary>
/// Складывает предупреждения и ошибки в <see cref="ErrorLogStore"/>,
/// чтобы их можно было посмотреть и сбросить со страницы /logs.html.
/// Обычные информационные записи не дублируются — они остаются в journald.
/// </summary>
public sealed class ErrorLogLoggerProvider : ILoggerProvider
{
    private readonly ErrorLogStore _store;

    public ErrorLogLoggerProvider(ErrorLogStore store) => _store = store;

    public ILogger CreateLogger(string categoryName) => new ErrorLogLogger(_store, categoryName);

    public void Dispose()
    {
    }

    private sealed class ErrorLogLogger : ILogger
    {
        private readonly ErrorLogStore _store;
        private readonly string _category;

        public ErrorLogLogger(ErrorLogStore store, string category)
        {
            _store = store;
            _category = category;
        }

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => logLevel >= LogLevel.Warning;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            if (!IsEnabled(logLevel))
                return;

            var message = formatter(state, exception);
            if (string.IsNullOrWhiteSpace(message) && exception is null)
                return;

            _store.Add(
                (ErrorLogLevel)(int)logLevel,
                _category,
                message,
                exception?.ToString());
        }
    }
}
