using Epic.DomainDrivenDesign.Domain;
using Epic.Infra.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Epic.DomainDrivenDesign.Data.Sql;

/// <summary>
/// Lets the module select SQL without moving database concerns into definition rules.
/// </summary>
public static class DomainDrivenDesignSqlRegistration
{
    /// <summary>
    /// Preserves one transaction per aggregate edit and opens no connection during registration.
    /// </summary>
    public static void AddDomainDrivenDesignDataSql(this IServiceCollection services, string databasePath)
    {
        services.AddDbContextFactory<DomainDrivenDesignDbContext>(options => EpicDatabase.Configure(options, databasePath));
        services.AddSingleton<IDefinitionStorageService, SqliteDefinitionStorageService>();
    }

    /// <summary>
    /// Requires deployed definition tables without applying migrations at startup.
    /// </summary>
    public static ValueTask VerifySchemaAsync(string databasePath, CancellationToken cancellationToken, ILogger? logger = null) =>
        SqliteSchemaValidationService.ReportFailureAsync(async () =>
        {
            await using var db = DomainDrivenDesignDbContext.Create(databasePath);
            await SqliteSchemaValidationService.VerifyAsync(db, "ConsolidatedBaseline", cancellationToken);
        }, logger);
}
