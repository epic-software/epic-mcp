using Microsoft.Extensions.Logging;

namespace Epic.Infra.Sqlite;

/// <summary>Checks generic settings storage once per selected package.</summary>
public static class SqliteSettingsSchemaService
{
    /// <summary>Blocks provider access until the owner-scoped settings schema is available.</summary>
    public static ValueTask VerifyReadyAsync(string databasePath, CancellationToken cancellationToken, ILogger? logger = null) => SqliteSchemaValidationService.ReportFailureAsync(async () =>
    {
        await using var db = SettingsDbContext.Create(databasePath);
        await SqliteSchemaValidationService.VerifyAsync(db, "PersistConfigurationSpecs", cancellationToken);
    }, logger);
}
