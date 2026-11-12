using Epic.Configuration;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Epic.Infra.Sql;

/// <summary>
/// Keeps installation settings on the shared EF model and database policy.
/// </summary>
public sealed class SettingsStore(string databasePath)
{
    /// <summary>
    /// Returns the preferences without tracking them beyond this unit of work.
    /// </summary>
    public AzureDevOpsSettings Read(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        using var db = EpicDbContextFactory.Create(databasePath, SqliteOpenMode.ReadOnly);
        return db.Set<AzureDevOpsSettings>().AsNoTracking().Single();
    }

    /// <summary>
    /// Saves both preferences together after domain validation.
    /// </summary>
    public void Save(AzureDevOpsSettings settings, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(settings);
        cancellationToken.ThrowIfCancellationRequested();
        using var db = EpicDbContextFactory.Create(databasePath);
        db.Update(settings);
        db.SaveChanges();
    }
}
