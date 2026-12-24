using Epic.Designer.Contracts;
using Epic.Designer.Data.EntityFramework.Sessions;
using Epic.Designer.Data.Sql.Requests;
using Epic.Infra.Sqlite;
using Epic.Workspace.Contracts;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Epic.Designer.Data.Sql;

/// <summary>
/// Registers Designer's SQL adapter and checks deployment readiness without migrating in the host.
/// </summary>
public static class DesignerPersistence
{
    // The migrations of the tables that the context maps: the newest that changes a Designer table, and the one that made
    // the record of requests, which typed requests write. Put every later migration that changes a Designer table in
    // front, and add the migration of any other table that the context comes to map.
    private static readonly string[] s_requiredMigrations = ["KeepWhoRecorded", "KeepRecordedEvidence", "CanonicalDesignerNames", "RecordRequests"];

    /// <summary>
    /// Binds the Designer store to its operation context factory.
    /// </summary>
    public static void AddDesignerPersistence(this IServiceCollection services, string path)
    {
        services.AddRequirementPersistence(path);
        Register<IDesignerDefinitionReader, IDesignerDefinitionWriter>(services, db => new DesignerDefinitionsSession(db));
        Register<IDesignerProcessReader, IDesignerProcessWriter>(services, db => new DesignerProcessesSession(db));
        Register<IDesignerScenarioCreationReader, IDesignerScenarioCreationWriter>(services, db => new DesignerProcessesSession(db));
        Register<IDesignerSourceReader, IDesignerSourceWriter>(services, db => new DesignerSourcesSession(db));
        Register<IDesignerEvidenceReader, IDesignerEvidenceWriter>(services, db => new DesignerEvidenceSession(db));
        Register<IDesignerWorkItemReader, IDesignerWorkItemWriter>(services, db => new DesignerWorkItemSession(db));
        services.AddSingleton<IDesignerReadStore<IDesignerTraceReader>>(provider =>
            new SqliteDesignerReadStore<IDesignerTraceReader>(provider.GetRequiredService<DesignerUnitOfWork>(), db => new DesignerTraceSession(db)));
        services.AddSingleton<IDesignerRequestStore>(provider => new SqliteDesignerRequestStore(provider.GetRequiredService<DesignerUnitOfWork>(),
            provider.GetRequiredService<IWorkspaceCatalogQueryService>()));
    }

    /// <summary>
    /// Enables shared workspace wording without activating Designer tools or provider integrations.
    /// </summary>
    public static void AddRequirementPersistence(this IServiceCollection services, string path)
    {
        services.AddDbContextFactory<DesignerDbContext>(options => EpicDatabase.Configure(options, path));
        services.AddSingleton(provider => new DesignerUnitOfWork(provider.GetRequiredService<IDbContextFactory<DesignerDbContext>>(),
            provider.GetService<ILogger<DesignerUnitOfWork>>(), provider.GetService<TimeProvider>()));
        services.AddSingleton<SqliteSnapshotReader<PlanningQuery, PlanningCatalogue>>(provider =>
            new DesignerPlanningReader(provider.GetRequiredService<IDbContextFactory<DesignerDbContext>>(),
                provider.GetRequiredService<IServiceProviderIsService>().IsService(typeof(IDesignerProcesses))).Read);
        services.AddSingleton<VerifyRequirementCatalogue>(provider => async cancellationToken =>
        {
            IDbContextFactory<DesignerDbContext> factory = provider.GetRequiredService<IDbContextFactory<DesignerDbContext>>();
            await using DesignerDbContext context = await factory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
            await context.Database.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
            await SqliteSchemaValidationService.VerifyColumnsAsync(context, ["DesignerRequirements"], cancellationToken).ConfigureAwait(false);
        });
        Register<IDesignerRequirementReader, IDesignerRequirementWriter>(services, db => new DesignerRequirementsSession(db));
    }

    /// <summary>
    /// Requires the migration and mapped columns before accepting Designer operations.
    /// </summary>
    public static ValueTask VerifySchemaAsync(string path, ILogger? logger, CancellationToken cancellationToken) =>
        SqliteSchemaValidationService.ReportFailureAsync(async () =>
        {
            var options = new DbContextOptionsBuilder<DesignerDbContext>();
            EpicDatabase.Configure(options, path);
            await using var context = new DesignerDbContext(options.Options);
            await SqliteSchemaValidationService.VerifyAsync(context, s_requiredMigrations, cancellationToken).ConfigureAwait(false);
        }, logger);

    private static void Register<TReader, TWriter>(IServiceCollection services, Func<DesignerDbContext, TWriter> create) where TWriter : TReader =>
        services.AddSingleton<IDesignerStore<TReader, TWriter>>(provider =>
            new SqliteDesignerStore<TReader, TWriter>(provider.GetRequiredService<DesignerUnitOfWork>(), create));
}
