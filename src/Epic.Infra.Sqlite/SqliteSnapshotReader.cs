using System.Data.Common;

namespace Epic.Infra.Sqlite;

/// <summary>
/// Lets a module project its own tables under a caller's existing snapshot or writer lock.
/// The result must be materialized before the caller resumes. Only the caller ends the transaction.
/// </summary>
public delegate TResult SqliteSnapshotReader<in TQuery, out TResult>(DbTransaction transaction, TQuery query, CancellationToken cancellationToken);
