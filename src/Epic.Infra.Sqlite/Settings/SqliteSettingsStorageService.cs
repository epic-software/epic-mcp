using System.Text.Json;
using Epic.Configuration;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace Epic.Infra.Sqlite;

/// <summary>Persists settings documents without coupling storage to their owner types.</summary>
public sealed class SqliteSettingsStorageService(string databasePath) : IConfigurationStorage
{
    /// <inheritdoc/>
    public async ValueTask SaveSpecificationsAsync(IReadOnlyCollection<ConfigurationSpec> specifications, CancellationToken cancellationToken)
    {
        await using var db = SettingsDbContext.Create(databasePath);
        await using IDbContextTransaction transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        foreach (ConfigurationSpec specification in specifications)
        {
            var json = JsonSerializer.Serialize(specification, JsonSerializerOptions.Web);
            await db.Database.ExecuteSqlAsync($"INSERT INTO ConfigurationSpecs (OwnerId, Json) VALUES ({specification.Id}, {json}) ON CONFLICT (OwnerId) DO UPDATE SET Json = excluded.Json", cancellationToken);
        }
        await transaction.CommitAsync(cancellationToken);
    }

    /// <inheritdoc/>
    public async ValueTask<IReadOnlyList<ConfigurationSpec>> ListSpecificationsAsync(IReadOnlyCollection<string> ownerIds, CancellationToken cancellationToken)
    {
        await using var db = SettingsDbContext.Create(databasePath);
        var documents = await db.Set<ConfigurationSpecRow>().AsNoTracking()
            .Where(row => ownerIds.Contains(row.OwnerId)).Select(row => row.Json).ToArrayAsync(cancellationToken);
        return documents.Select(json => JsonSerializer.Deserialize<ConfigurationSpec>(json, JsonSerializerOptions.Web)!).ToArray();
    }

    /// <inheritdoc/>
    public async ValueTask<JsonElement?> GetValuesAsync(string ownerId, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(ownerId);
        await using var db = SettingsDbContext.Create(databasePath);
        var json = await db.Set<SettingsDocumentRow>().AsNoTracking().Where(row => row.OwnerId == ownerId).Select(row => row.Json).SingleOrDefaultAsync(cancellationToken);
        return json is null ? null : JsonSerializer.Deserialize<JsonElement>(json);
    }

    /// <inheritdoc/>
    public async ValueTask SaveValuesAsync(string ownerId, JsonElement values, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(ownerId);
        var json = values.GetRawText();
        await using var db = SettingsDbContext.Create(databasePath);
        await db.Database.ExecuteSqlAsync($"INSERT INTO SettingsDocuments (OwnerId, Json) VALUES ({ownerId}, {json}) ON CONFLICT (OwnerId) DO UPDATE SET Json = excluded.Json", cancellationToken);
    }
}
