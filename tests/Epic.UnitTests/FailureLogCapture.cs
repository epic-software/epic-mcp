using System.Collections.Concurrent;
using Microsoft.Extensions.Logging;

namespace Epic.UnitTests;

/// <summary>
/// Captures structured logs and the scopes visible at the point where they were written.
/// </summary>
internal sealed class FailureLogCapture : ILoggerProvider, ISupportExternalScope
{
    private IExternalScopeProvider _scopes = new LoggerExternalScopeProvider();

    internal ConcurrentQueue<Entry> Entries { get; } = new();

    public ILogger CreateLogger(string categoryName) => new Capture(categoryName, this);

    public void SetScopeProvider(IExternalScopeProvider scopeProvider) => _scopes = scopeProvider;

    public void Dispose()
    {
    }

    internal sealed record Entry(string Category, LogLevel Level, EventId Event, string Message, Exception? Cause,
        IReadOnlyDictionary<string, object?> Scope);

    private sealed class Capture(string category, FailureLogCapture owner) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => owner._scopes.Push(state);

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            var fields = new Dictionary<string, object?>(StringComparer.Ordinal);
            owner._scopes.ForEachScope((scope, target) =>
            {
                if (scope is IEnumerable<KeyValuePair<string, object?>> values)
                {
                    foreach ((string name, object? value) in values)
                    {
                        target[name] = value;
                    }
                }
            }, fields);
            owner.Entries.Enqueue(new(category, logLevel, eventId, formatter(state, exception), exception, fields));
        }
    }
}
