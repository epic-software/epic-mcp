using Epic.Index.Data.Sql;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Epic.Modules.Index.Composition;

/// <summary>
/// Keeps the indexes of this installation in its SQLite database.
/// </summary>
/// <param name="databasePath">The absolute path of the database, which the program resolved at start.</param>
internal sealed class SqliteIndexStorage(string databasePath) : IIndexStorageProvider
{
    /// <inheritdoc/>
    /// <remarks>The SQLite storage serves every operation of the module.</remarks>
    public IndexStoragePorts Ports => IndexStoragePorts.All;

    /// <inheritdoc/>
    public void ConfigureServices(IServiceCollection services) => services.AddIndexDataSql(databasePath);

    /// <inheritdoc/>
    /// <remarks>A database whose schema was not provisioned stops the start, before a tool can fail on it.</remarks>
    public ValueTask InitializeAsync(IServiceProvider services, CancellationToken cancellationToken) =>
        IndexSqlRegistration.VerifySchemaAsync(databasePath, cancellationToken, services.GetService<ILogger<IndexModule>>());
}
