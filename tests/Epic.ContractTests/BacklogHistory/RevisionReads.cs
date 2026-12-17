using System.Collections.Concurrent;
using System.Data.Common;
using System.Diagnostics;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace Epic.ContractTests.BacklogHistory;

/// <summary>
/// Records, per finished query on one ledger table, how many reads EF performed on the database reader, and the query itself.
/// </summary>
/// <remarks>
/// A query that returns n rows reads n + 1 times: the last read reports the end. EF publishes diagnostics
/// process-wide, so only queries on the given database file are recorded. Writes are not queries and are left out.
/// </remarks>
internal sealed class RevisionReads : IObserver<DiagnosticListener>, IObserver<KeyValuePair<string, object?>>, IDisposable
{
    private readonly string _path;
    private readonly string _from;
    private readonly ConcurrentQueue<Query> _queries = new();
    private readonly IDisposable _subscription;
    private readonly ConcurrentBag<IDisposable> _listeners = [];

    /// <summary>
    /// Starts recording the queries on <paramref name="table"/>, by default the revision table, immediately.
    /// </summary>
    internal RevisionReads(string path, string table = "BacklogRevisions")
    {
        _path = path;
        _from = $"FROM \"{table}\"";
        _subscription = DiagnosticListener.AllListeners.Subscribe(this);
    }

    /// <summary>
    /// The reads of each query in the order the queries finished.
    /// </summary>
    internal int[] PerQuery => [.. _queries.Select(query => query.Reads)];

    /// <summary>
    /// The queries in the order they finished.
    /// </summary>
    internal Query[] Queries => [.. _queries];

    /// <inheritdoc />
    public void OnNext(DiagnosticListener value)
    {
        if (value.Name == DbLoggerCategory.Name)
        {
            _listeners.Add(value.Subscribe(this));
        }
    }

    /// <inheritdoc />
    public void OnNext(KeyValuePair<string, object?> value)
    {
        if (value.Key == RelationalEventId.DataReaderDisposing.Name && value.Value is DataReaderDisposingEventData data
            && data.Command.Connection?.DataSource == _path
            && data.Command.CommandText.StartsWith("SELECT", StringComparison.Ordinal)
            && data.Command.CommandText.Contains(_from, StringComparison.Ordinal))
        {
            _queries.Enqueue(new(data.Command.CommandText,
                [.. data.Command.Parameters.Cast<DbParameter>().Select(parameter => (parameter.ParameterName, parameter.Value))], data.ReadCount));
        }
    }

    /// <inheritdoc />
    public void OnCompleted() { }

    /// <inheritdoc />
    public void OnError(Exception error) { }

    /// <inheritdoc />
    public void Dispose()
    {
        _subscription.Dispose();
        foreach (IDisposable listener in _listeners)
        {
            listener.Dispose();
        }
    }

    /// <summary>
    /// The text of one query, the parameter values it ran with and the reads it performed.
    /// </summary>
    internal sealed record Query(string Text, (string Name, object? Value)[] Parameters, int Reads);
}
