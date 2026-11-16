namespace Epic.Infra.Sqlite;

/// <summary>
/// Gives operators a recovery path without exposing the configured file location.
/// </summary>
public sealed class SqliteSchemaException(string? detail = null) : InvalidOperationException(
    (detail is null ? "" : detail + " ") + "Unsupported Epic database schema. Run dotnet ef database update --project src/Epic.Database.Migrations with the matching source checkout and an absolute EPIC_DATABASE path, or use the Epic version that owns this file.");
