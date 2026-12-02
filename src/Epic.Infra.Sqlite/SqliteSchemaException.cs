namespace Epic.Infra.Sqlite;

/// <summary>
/// Gives operators a recovery path without exposing the configured file location.
/// </summary>
public sealed class SqliteSchemaException(string? detail = null) : InvalidOperationException(
    (detail is null ? "" : detail + " ") + "Unsupported Epic database schema. Run ./epic.ps1 database -Build <publish-directory> -Database <absolute-path> with the matching Epic version, or use the Epic version that owns this file.");
