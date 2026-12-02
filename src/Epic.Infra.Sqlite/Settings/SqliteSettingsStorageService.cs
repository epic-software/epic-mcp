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
        // The transaction takes the SQLite writer lock before the read, so no other writer can add or change these rows before the save.
        await using IDbContextTransaction transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        string[] ownerIds = specifications.Select(specification => specification.Id).ToArray();
        Dictionary<string, ConfigurationSpecRow> retained = await db.Set<ConfigurationSpecRow>()
            .Where(row => ownerIds.Contains(row.OwnerId)).ToDictionaryAsync(row => row.OwnerId, StringComparer.Ordinal, cancellationToken);
        foreach (ConfigurationSpec specification in specifications)
        {
            var json = JsonSerializer.Serialize(specification, JsonSerializerOptions.Web);
            if (retained.TryGetValue(specification.Id, out ConfigurationSpecRow? row))
            {
                row.Json = json;
            }
            else
            {
                retained.Add(specification.Id, db.Add(new ConfigurationSpecRow { OwnerId = specification.Id, Json = json }).Entity);
            }
        }

        await db.SaveChangesAsync(cancellationToken);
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
        // The transaction takes the SQLite writer lock before the read, so two first saves for one owner cannot both insert.
        await using IDbContextTransaction transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        SettingsDocumentRow? document = await db.Set<SettingsDocumentRow>().SingleOrDefaultAsync(row => row.OwnerId == ownerId, cancellationToken);
        if (document is null)
        {
            db.Add(new SettingsDocumentRow { OwnerId = ownerId, Json = json });
        }
        else
        {
            document.Json = json;
        }

        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }
}
