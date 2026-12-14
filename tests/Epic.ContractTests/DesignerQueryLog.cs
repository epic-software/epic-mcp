using System.Collections.Concurrent;
using Microsoft.Extensions.Logging;

namespace Epic.ContractTests;

/// <summary>
/// Verifies the predicates actually sent by EF without issuing custom SQL.
/// </summary>
internal sealed class DesignerQueryLog : ILoggerProvider, ILogger
{
    private readonly ConcurrentQueue<string> _commands = new();

    /// <inheritdoc />
    public ILogger CreateLogger(string categoryName) => this;

    /// <inheritdoc />
    public void Dispose()
    {
    }

    /// <inheritdoc />
    public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

    /// <inheritdoc />
    public bool IsEnabled(LogLevel logLevel) => logLevel >= LogLevel.Information;

    /// <inheritdoc />
    public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
    {
        if (eventId.Id == 20101)
        {
            _commands.Enqueue(formatter(state, exception));
        }
    }

    /// <summary>
    /// Starts a new operation's command capture.
    /// </summary>
    internal void Clear() => _commands.Clear();

    /// <summary>
    /// Counts queries independently of the number of inserts in the same operation.
    /// </summary>
    internal int ReadCount => _commands.Count(command => command.Contains("SELECT ", StringComparison.Ordinal));

    /// <summary>
    /// Reads the generated WHERE clauses for a selected table.
    /// </summary>
    internal string[] Predicates(string table) => _commands.Where(command => command.Contains($"FROM \"{table}\"", StringComparison.Ordinal))
        .Select(command =>
        {
            int start = command.IndexOf("WHERE ", StringComparison.Ordinal);
            return start >= 0 ? command[start..] : "";
        })
        .ToArray();

    /// <summary>
    /// Requires every read of the selected table to include the expected scope.
    /// </summary>
    internal async Task AssertReadsAreScopedTo(string table, string column)
    {
        string[] predicates = Predicates(table);
        await Assert.That(predicates).IsNotEmpty();
        foreach (var predicate in predicates)
        {
            await Assert.That(predicate).Contains($"\"{column}\"", StringComparison.Ordinal);
        }
    }
}
