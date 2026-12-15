using Epic.Backlog.Data.Remote;
using Epic.Backlog.Data.Sql;
using Epic.Designer.Contracts;
using Epic.Infra.Hosted.Addressing;
using Epic.Infra.Hosted.Http;
using Epic.Infra.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Epic.Modules.Backlog.Composition;

/// <summary>
/// Uses the installation database for private plans and Index's host connection for shared plans.
/// </summary>
public static class LocalBacklogModule
{
    /// <summary>
    /// The composition root supplies the shared requirement catalogue without enabling additional tools.
    /// </summary>
    public static BacklogModule Create(string databasePath, Action<IServiceCollection, string> addCatalogue, HostSettings? hosted = null) =>
        new(new Installation(EpicDatabase.RequirePath(databasePath), addCatalogue, hosted));

    private sealed class Installation(string path, Action<IServiceCollection, string> addCatalogue, HostSettings? hosted) : IBacklogInstallation
    {
        public string? Address { get; } = hosted?.Address.ToString();

        public void ConfigureServices(IServiceCollection services)
        {
            addCatalogue(services, path);
            services.AddBacklogPersistence(path);
            if (hosted is not null)
            {
                services.AddHostConnection(hosted);
                services.AddBacklogDataRemote();
            }
        }

        public async ValueTask InitializeAsync(IServiceProvider services, CancellationToken cancellationToken)
        {
            ILogger<BacklogModule>? logger = services.GetService<ILogger<BacklogModule>>();
            await BacklogPersistence.VerifySchemaAsync(path, logger, cancellationToken).ConfigureAwait(false);
            VerifyRequirementCatalogue verify = services.GetRequiredService<VerifyRequirementCatalogue>();
            await SqliteSchemaValidationService.ReportFailureAsync(() => verify(cancellationToken), logger).ConfigureAwait(false);
        }
    }
}
