using Epic.Infra.Sql.Findings;
using Epic.Infra.Sql.Configuration;
using Epic.Labs.Findings.Domain;
using Epic.Labs.Findings.Domain.Base;
using Epic.Labs.Findings.Domain.Flag;
using Microsoft.EntityFrameworkCore;

namespace Epic.Infra.Sql;

/// <summary>
/// Owns the authoritative SQLite model and migration history.
/// </summary>
internal sealed class EpicDbContext(DbContextOptions<EpicDbContext> options) : DbContext(options)
{
    private static readonly ReviewMaterialization Materialization = new();

    /// <inheritdoc/>
    protected override void OnConfiguring(DbContextOptionsBuilder options) => options.AddInterceptors(Materialization);

    /// <inheritdoc/>
    public override int SaveChanges(bool acceptAllChangesOnSuccess)
    {
        PrepareReviews();
        return base.SaveChanges(acceptAllChangesOnSuccess);
    }

    /// <inheritdoc/>
    public override Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
    {
        PrepareReviews();
        return base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
    }

    private void PrepareReviews()
    {
        foreach (var entry in ChangeTracker.Entries().Where(x => x.State is EntityState.Added or EntityState.Modified).ToArray())
        {
            if (entry.Entity is ConcernContentRevision revision)
            {
                entry.Property("RevisionId").CurrentValue = revision.Reference.RevisionId.Value;
                entry.Property("RepositoryKey").CurrentValue = revision.Reference.Scope.RepositoryKey.Value;
                entry.Property("Title").CurrentValue = revision.Content.Title;
                entry.Property("ShortDescription").CurrentValue = revision.Content.ShortDescription;
                entry.Property("Severity").CurrentValue = revision.Content.Severity.Value;
            }
            if (entry.Entity is Finding finding)
            {
                entry.Property("CreatedOffsetMinutes").CurrentValue = (short)finding.CreatedAt.Offset.TotalMinutes;
                entry.Property("UpdatedOffsetMinutes").CurrentValue = (short)finding.UpdatedAt.Offset.TotalMinutes;
                var ordinal = 0;
                foreach (var note in finding.Notes) Entry(note).Property("Ordinal").CurrentValue = ordinal++;
            }
            if (entry.Entity is Flag flag) entry.Property("RaisedOffsetMinutes").CurrentValue = (short)flag.RaisedAt.Offset.TotalMinutes;
            if (entry.Entity is FlagDecision decision)
            {
                entry.Property("DecidedOffsetMinutes").CurrentValue = (short)decision.DecidedAt.Offset.TotalMinutes;
                entry.Property("Outcome").CurrentValue = decision.FindingId is null ? "Dismissed" : "Accepted";
                entry.Property("FindingInitialRevisionId").CurrentValue = decision.AcceptedContentRevisionId?.RevisionId.Value;
            }
        }
    }

    /// <inheritdoc/>
    protected override void OnModelCreating(ModelBuilder model)
    {
        model.ApplyConfiguration(new SettingsConfiguration());
        model.ApplyConfiguration(new WorkspaceConfiguration());
        DefinitionSchema.Configure(model);
        model.ApplyConfiguration(new WorkspaceRepositoryConfiguration());
        model.ApplyConfiguration(new ProviderConnectionConfiguration());
        model.ApplyConfiguration(new RepositoryRemoteConfiguration());
        model.ApplyConfiguration(new RepositoryConfiguration());
        model.ApplyConfiguration(new PullRequestConfiguration());
        model.ApplyConfiguration(new WorkspacePullRequestReviewConfiguration());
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
        model.ApplyConfiguration(new IndexProjectWorkspaceConfiguration());
        DossierSchema.Configure(model);
    }
}
