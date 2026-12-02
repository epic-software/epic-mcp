using System.Collections.Concurrent;
using System.Diagnostics;
using Epic.Infra.Sqlite;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace Epic.ContractTests;

internal static class SqliteQueryPlan
{
    internal static List<string> Plan(string path, CapturedCommand command)
    {
        using var connection = new SqliteConnection(EpicDatabase.ConnectionString(path, SqliteOpenMode.ReadOnly));
        connection.Open();
        using SqliteCommand explain = connection.CreateCommand();
        explain.CommandText = "EXPLAIN QUERY PLAN " + command.Sql;
        foreach ((string? name, object? value) in command.Parameters)
        {
            explain.Parameters.AddWithValue(name, value);
        }

        using SqliteDataReader reader = explain.ExecuteReader();
        var plan = new List<string>();
        while (reader.Read())
        {
            plan.Add(reader.GetString(3));
        }

        return plan;
    }

    internal sealed record CapturedCommand(string Sql, (string Name, object Value)[] Parameters);

    internal sealed class Commands : IObserver<DiagnosticListener>, IObserver<KeyValuePair<string, object?>>, IDisposable
    {
        private readonly string _path;
        private readonly IDisposable _subscription;
        private readonly List<IDisposable> _listeners = [];
        internal ConcurrentQueue<CapturedCommand> Executed { get; } = new();
        internal Commands(string path)
        {
            this._path = path;
            _subscription = DiagnosticListener.AllListeners.Subscribe(this);
        }
        public void OnNext(DiagnosticListener value)
        {
            if (value.Name == DbLoggerCategory.Name)
            {
                _listeners.Add(value.Subscribe(this));
            }
        }
        public void OnNext(KeyValuePair<string, object?> value)
        {
            if (value.Key == RelationalEventId.CommandExecuted.Name && value.Value is CommandExecutedEventData data
                && data.Command.Connection?.DataSource == _path)
            {
                Executed.Enqueue(new(data.Command.CommandText, data.Command.Parameters.Cast<SqliteParameter>().Select(parameter => (parameter.ParameterName, parameter.Value!)).ToArray()));
            }
        }
        public void OnCompleted() { }
        public void OnError(Exception error) { }
        public void Dispose()
        {
            _subscription.Dispose();
            foreach (IDisposable listener in _listeners)
            {
                listener.Dispose();
            }
        }
    }
}
