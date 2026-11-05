using Epic.Infra.Sql.Findings;
using Microsoft.EntityFrameworkCore;

namespace Epic.Infra.Sql;

/// <summary>
/// Owns the authoritative SQLite model and migration history.
/// </summary>
internal sealed class EpicDbContext(DbContextOptions<EpicDbContext> options) : DbContext(options)
{
    /// <inheritdoc/>
    protected override void OnModelCreating(ModelBuilder model)
    {
        model.ApplyConfiguration(new WorkspaceConfiguration());
        DefinitionSchema.Configure(model);
        model.ApplyConfiguration(new WorkspaceRepositoryConfiguration());
        model.ApplyConfiguration(new ProviderConnectionConfiguration());
        model.ApplyConfiguration(new RepositoryRemoteConfiguration());
        model.ApplyConfiguration(new RepositoryConfiguration());
        model.ApplyConfiguration(new PullRequestConfiguration());
        model.ApplyConfiguration(new RevisionConfiguration());
        model.ApplyConfiguration(new FindingConfiguration());
        model.ApplyConfiguration(new NoteConfiguration());
        model.ApplyConfiguration(new RegistrationReceiptConfiguration());
        model.ApplyConfiguration(new FlagConfiguration());
        model.ApplyConfiguration(new FlagDecisionConfiguration());
        model.ApplyConfiguration(new FindingDisplayNumberConfiguration());
        model.ApplyConfiguration(new FlagDisplayNumberConfiguration());
        model.ApplyConfiguration(new IndexConfiguration());
        model.ApplyConfiguration(new IndexFolderConfiguration());
        model.ApplyConfiguration(new IndexDocumentConfiguration());
        model.ApplyConfiguration(new IndexDocumentPayloadConfiguration());
        model.ApplyConfiguration(new IndexSummaryRequestConfiguration());
    }
}
