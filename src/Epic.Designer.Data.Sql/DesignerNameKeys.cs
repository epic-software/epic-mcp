using System.Data.Common;
using Epic.Primitives;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace Epic.Designer.Data.Sql;

/// <summary>
/// Registers the aggregate's canonical name key on each Designer or deployment connection.
/// </summary>
/// <remarks>The unique indexes retain each virtual key, which lets SQLite add the columns in place.</remarks>
internal sealed class DesignerNameKeys : DbConnectionInterceptor
{
    /// <summary>
    /// Names the computed key column indexed inside each definition's scope.
    /// </summary>
    internal const string Column = "NameKey";

    /// <summary>
    /// Defines the expression that computes the indexed key from the authored name.
    /// </summary>
    internal const string Expression = FunctionName + "(\"Name\")";

    private const string FunctionName = "epic_name_key";

    /// <inheritdoc />
    public override void ConnectionOpened(DbConnection connection, ConnectionEndEventData eventData) => Register(connection);

    /// <inheritdoc />
    public override Task ConnectionOpenedAsync(DbConnection connection, ConnectionEndEventData eventData, CancellationToken cancellationToken = default)
    {
        Register(connection);
        return Task.CompletedTask;
    }

    private static void Register(DbConnection connection)
    {
        if (connection is SqliteConnection sqlite)
        {
            sqlite.CreateFunction<string, string>(FunctionName, ModelName.Key, isDeterministic: true);
        }
    }
}
