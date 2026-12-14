using Epic.Index.Data.Sql;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Epic.Modules.Index;

/// <summary>
/// Keeps the indexes of an installation in a SQLite database file, which is the storage of local Epic.
/// </summary>
/// <param name="databasePath">The absolute path of the database file, as the host of the module checked it.</param>
internal sealed class SqliteIndexStorageProvider(string databasePath) : IIndexStorageProvider
{
    /// <inheritdoc/>
    public void ConfigureServices(IServiceCollection services) => services.AddIndexDataSql(databasePath);

    /// <inheritdoc/>
    /// <remarks>Deployment prepares the database. The check creates no file.</remarks>
    public ValueTask InitializeAsync(IServiceProvider services, CancellationToken cancellationToken) =>
        IndexSqlRegistration.VerifySchemaAsync(databasePath, cancellationToken, services.GetService<ILogger<IndexModule>>());
}
