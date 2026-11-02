using System.Globalization;
using Microsoft.Data.Sqlite;
using ModelContextProtocol;

namespace Epic.Labs.Findings;

/// <summary>
/// Atomically stores each Finding with its operation key to support replay after response loss.
/// </summary>
/// <remarks>
/// A cancellation-aware semaphore serializes calls. Connections are operation-local and unpooled. MOD101/MOD102 messages are safe for callers; InnerException retains the original storage failure for local diagnosis. No automatic write retry occurs.
/// </remarks>
/// <param name="databasePath">Writable SQLite file path; resolved to an absolute path.</param>
internal sealed class SqliteFindingRepository(string databasePath) : IFindingRepository, IDisposable
{
    private readonly SemaphoreSlim gate = new(1, 1);
    private readonly string connectionString = new SqliteConnectionStringBuilder
    {
        DataSource = Path.GetFullPath(databasePath), Pooling = false
    }.ToString();

    /// <inheritdoc/>
    public ValueTask InitializeAsync(CancellationToken cancellationToken) => ExecuteAsync(async connection =>
    {
        using var command = connection.CreateCommand();
        command.CommandText = """
            CREATE TABLE IF NOT EXISTS findings (
                id TEXT PRIMARY KEY, operation_key TEXT NOT NULL UNIQUE,
                title TEXT NOT NULL, description TEXT NOT NULL, registered_at TEXT NOT NULL);
            """;
        await command.ExecuteNonQueryAsync(cancellationToken);
        return true;
    }, cancellationToken).AsVoid();

    /// <inheritdoc/>
    public ValueTask<Finding> RegisterAsync(RegisterFinding request, CancellationToken cancellationToken) => ExecuteAsync(async connection =>
    {
        using var transaction = connection.BeginTransaction(deferred: false);
        using var existing = connection.CreateCommand();
        existing.Transaction = transaction;
        existing.CommandText = "SELECT id, operation_key, title, description, registered_at FROM findings WHERE operation_key = $key";
        existing.Parameters.AddWithValue("$key", request.OperationKey);
        Finding? reconciled;
        using (var reader = await existing.ExecuteReaderAsync(cancellationToken))
            reconciled = await reader.ReadAsync(cancellationToken) ? Read(reader) : null;
        if (reconciled is not null)
        {
            if (reconciled.Title != request.Title.Trim() || reconciled.Description != request.Description.Trim())
                throw new ArgumentException("Operation key already belongs to different Finding content.");
            transaction.Commit();
            return reconciled;
        }
        var finding = new Finding(Guid.NewGuid().ToString("N"), request.OperationKey, request.Title, request.Description, DateTimeOffset.UtcNow);
        using var insert = connection.CreateCommand();
        insert.Transaction = transaction;
        insert.CommandText = "INSERT INTO findings VALUES ($id, $key, $title, $description, $at)";
        insert.Parameters.AddWithValue("$id", finding.Id);
        insert.Parameters.AddWithValue("$key", finding.OperationKey);
        insert.Parameters.AddWithValue("$title", finding.Title);
        insert.Parameters.AddWithValue("$description", finding.Description);
        insert.Parameters.AddWithValue("$at", finding.RegisteredAt.ToString("O", CultureInfo.InvariantCulture));
        await insert.ExecuteNonQueryAsync(cancellationToken);
        // Once committed, cancellation is not rollback. A retry must reuse the operation key.
        try { transaction.Commit(); }
        catch (Exception error) when (error is SqliteException or IOException)
        {
            throw new McpException("MOD102: Registration outcome is uncertain. Reconcile using the same operation key.", error);
        }
        return finding;
    }, cancellationToken);

    /// <inheritdoc/>
    public ValueTask<Finding?> GetAsync(string id, CancellationToken cancellationToken) => ExecuteAsync(async connection =>
    {
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT id, operation_key, title, description, registered_at FROM findings WHERE id = $id";
        command.Parameters.AddWithValue("$id", id);
        using var reader = await command.ExecuteReaderAsync(cancellationToken);
        return await reader.ReadAsync(cancellationToken) ? Read(reader) : null;
    }, cancellationToken);

    /// <inheritdoc/>
    public ValueTask<IReadOnlyList<Finding>> QueryAsync(string? text, CancellationToken cancellationToken) => ExecuteAsync<IReadOnlyList<Finding>>(async connection =>
    {
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT id, operation_key, title, description, registered_at FROM findings
            WHERE instr(lower(title), lower($text)) > 0 OR instr(lower(description), lower($text)) > 0
            ORDER BY registered_at DESC, id LIMIT 100
            """;
        command.Parameters.AddWithValue("$text", text?.Trim() ?? "");
        using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var findings = new List<Finding>();
        while (await reader.ReadAsync(cancellationToken)) findings.Add(Read(reader));
        return findings;
    }, cancellationToken);

    private async ValueTask<T> ExecuteAsync<T>(Func<SqliteConnection, Task<T>> operation, CancellationToken cancellationToken)
    {
        await gate.WaitAsync(cancellationToken);
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(databasePath))!);
            using var connection = new SqliteConnection(connectionString);
            await connection.OpenAsync(cancellationToken);
            return await operation(connection);
        }
        catch (SqliteException error) { throw new McpException("MOD101: Finding store is unavailable. Reconcile writes with the same operation key.", error); }
        catch (IOException error) { throw new McpException("MOD101: Finding store is unavailable.", error); }
        catch (UnauthorizedAccessException error) { throw new McpException("MOD101: Finding store is unavailable.", error); }
        finally { gate.Release(); }
    }

    private static Finding Read(SqliteDataReader reader) => new(reader.GetString(0), reader.GetString(1), reader.GetString(2),
        reader.GetString(3), DateTimeOffset.Parse(reader.GetString(4), CultureInfo.InvariantCulture));
    /// <inheritdoc/>
    public void Dispose() => gate.Dispose();
}

/// <summary>
/// Awaits schema-creation results without exposing the infrastructure's placeholder value.
/// </summary>
internal static class ValueTaskExtensions
{
    /// <summary>
    /// Preserves completion, cancellation and exception identity while discarding a result.
    /// </summary>
    /// <param name="task">Operation whose result is irrelevant to the lifecycle caller.</param>
    /// <returns>Completion after the original operation finishes.</returns>
    public static async ValueTask AsVoid<T>(this ValueTask<T> task) => _ = await task;
}
