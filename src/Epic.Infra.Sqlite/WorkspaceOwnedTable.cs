using Microsoft.Data.Sqlite;

namespace Epic.Infra.Sqlite;

/// <summary>
/// Describes how maintenance SQL reaches a table's workspace from a scoped row.
/// </summary>
/// <param name="Name">The deployed table name.</param>
/// <param name="Ownership">The workspace key expression with @ standing for the row alias.</param>
public sealed record WorkspaceOwnedTable(string Name, string Ownership = "@.WorkspaceId")
{
    /// <summary>
    /// Lets an owning module remove a constrained graph in its required order.
    /// </summary>
    public Func<SqliteTransaction, Guid, CancellationToken, int>? DeleteGraph { get; init; }

    /// <summary>
    /// Binds the scope expression to an alias in a maintenance query.
    /// </summary>
    public string Owner(string alias) => Ownership.Replace("@", alias, StringComparison.Ordinal);
}
