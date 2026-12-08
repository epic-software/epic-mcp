using Epic.Database.Migrations.Migrations;
using Microsoft.Data.Sqlite;

namespace Epic.Database.Migrations;

/// <summary>
/// Lends the Designer name key migration the two functions SQLite cannot express itself.
/// </summary>
/// <remarks>
/// The functions exist on the schema preparation connection only while the migration runs. The keys they
/// write are stored text, so no connection needs a function to read or change the upgraded database.
/// </remarks>
internal static class DesignerNameKeyUpgrade
{
    /// <summary>
    /// Registers the key and collision functions on the connection that runs the migration.
    /// </summary>
    /// <param name="connection">The open schema preparation connection.</param>
    internal static void Register(SqliteConnection connection)
    {
        // Frozen with the migration: retained rows keep the key of the build that upgraded them, whatever the
        // Designer domain writes later.
        connection.CreateFunction<string, string>(_20261208070336_CanonicalDesignerNames.NameKeyFunction,
            static name => name.ToUpperInvariant(), isDeterministic: true);
        connection.CreateFunction<string, string, string, long>(_20261208070336_CanonicalDesignerNames.NameCollisionFunction,
            static (owner, first, second) => throw new InvalidDataException(
                $"Designer names '{first}' and '{second}' in {owner} differ only by case. Rename one of them, then prepare the database again."));
    }

    /// <summary>
    /// Removes both functions, whether or not the migration completed.
    /// </summary>
    /// <param name="connection">The connection given to <see cref="Register"/>.</param>
    internal static void Remove(SqliteConnection connection)
    {
        connection.CreateFunction<string, string>(_20261208070336_CanonicalDesignerNames.NameKeyFunction, null);
        connection.CreateFunction<string, string, string, long>(_20261208070336_CanonicalDesignerNames.NameCollisionFunction, null);
    }
}
