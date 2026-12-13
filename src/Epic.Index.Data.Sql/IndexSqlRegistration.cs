using Epic.Index;
using Epic.Index.Data.Sql.Publishing;
using Epic.Infra.Sqlite;
using Epic.Workspace.Contracts;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;

namespace Epic.Index.Data.Sql;

/// <summary>
/// Lets the Index module select SQL storage without changing Index operations.
/// </summary>
public static class IndexSqlRegistration
{
    /// <summary>
    /// Keeps Index operations independent of SQLite construction.
    /// </summary>
    /// <param name="services">The composition service collection.</param>
    /// <param name="databasePath">The shared SQLite database file path.</param>
    /// <remarks>
    /// Registers one singleton adapter per port. Each operation owns its context and any transaction it needs.
    /// The composition must also register <see cref="IWorkspaceCatalogQueryService"/>.
    /// Registration does not create or migrate the database.
    /// Deployment must provision the schema before module initialization.
    /// </remarks>
    public static void AddIndexDataSql(this IServiceCollection services, string databasePath)
    {
        services.TryAddSingleton(TimeProvider.System);
        services.AddDbContextFactory<IndexDbContext>(options => EpicDatabase.Configure(options, databasePath));
        services.AddSingleton<IIndexCatalogStore, SqliteIndexCatalogStore>();
        services.AddSingleton<IIndexDocumentStore, SqliteIndexDocumentStore>();
        services.AddSingleton<IIndexDocumentReader>(static provider => provider.GetRequiredService<IIndexDocumentStore>());
        services.AddSingleton<IIndexChangeStore, SqliteIndexChangeStore>();
        services.AddSingleton<IIndexSummaryStore, SqliteIndexSummaryStore>();
        services.AddSingleton<IDossierStore, SqliteDossierStore>();
        services.AddSingleton<IIndexPublishReceipts, SqliteIndexPublishReceipts>();
    }

    /// <summary>
    /// Requires the deployed schema and catalog before the package serves requests.
    /// </summary>
    /// <param name="databasePath">The prepared SQLite database file.</param>
    /// <param name="cancellationToken">Cancels the schema checks.</param>
    /// <param name="logger">Receives recovery diagnostics when the schema is unavailable.</param>
    /// <returns>Completion when this adapter can serve requests.</returns>
    /// <remarks>Deployment owns migrations; startup only verifies the schema.</remarks>
    public static ValueTask VerifySchemaAsync(string databasePath, CancellationToken cancellationToken, ILogger? logger = null) =>
        SqliteSchemaValidationService.ReportFailureAsync(async () =>
        {
            await using var db = IndexDbContext.Create(databasePath);
            await SqliteSchemaValidationService.VerifyAsync(db, "KeepPublishReceipts", cancellationToken);
        }, logger);
}
