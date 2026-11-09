using Microsoft.EntityFrameworkCore;

namespace Epic.Infra.Sql;

/// <summary>
/// Keeps each saved dossier map bound to exact page revisions and uploaded sources.
/// </summary>
internal static class DossierSchema
{
    /// <summary>
    /// Restricts page pins to the owning dossier so stored links cannot cross subjects.
    /// </summary>
    internal static void Configure(ModelBuilder model)
    {
        model.Entity<DossierRow>(row =>
        {
            row.ToTable("IndexDossiers");
            row.HasKey(x => x.DossierId);
            row.HasOne<IndexRow>().WithMany().HasForeignKey(x => new { x.WorkspaceId, x.IndexKey }).OnDelete(DeleteBehavior.Restrict);
        });

        model.Entity<DossierRecordingRow>(row =>
        {
            row.ToTable("IndexRecordings");
            row.HasKey(x => x.RecordingId);
            row.HasAlternateKey(x => new { x.DossierId, x.RecordingId });
            row.HasOne<DossierRow>().WithMany().HasForeignKey(x => x.DossierId).OnDelete(DeleteBehavior.Restrict);
        });

        model.Entity<DossierRecordingRevisionRow>(row =>
        {
            row.ToTable("IndexRecordingRevisions");
            row.HasKey(x => new { x.DossierId, x.RecordingRevisionId });
            row.HasOne<DossierRecordingRow>().WithMany().HasForeignKey(x => new { x.DossierId, x.RecordingId })
                .HasPrincipalKey(x => new { x.DossierId, x.RecordingId }).OnDelete(DeleteBehavior.Restrict);
        });

        model.Entity<DossierStatementRevisionRow>(row =>
        {
            row.ToTable("IndexStatementRevisions");
            row.HasKey(x => new { x.DossierId, x.StatementRevisionId });
            row.HasOne<DossierRow>().WithMany().HasForeignKey(x => x.DossierId).OnDelete(DeleteBehavior.Restrict);
        });

        model.Entity<DossierRevisionRow>(row =>
        {
            row.ToTable("IndexDossierRevisions");
            row.HasKey(x => x.RevisionId);
            row.HasAlternateKey(x => new { x.DossierId, x.RevisionId });
            row.HasIndex(x => new { x.DossierId, x.Sequence }).IsUnique();
            row.HasOne<DossierRow>().WithMany().HasForeignKey(x => x.DossierId).OnDelete(DeleteBehavior.Restrict);
            row.HasOne<DossierRecordingRevisionRow>().WithMany()
                .HasForeignKey(x => new { x.DossierId, x.MainRecordingRevisionId }).OnDelete(DeleteBehavior.Restrict);
        });

        model.Entity<DossierPageLinkRow>(row =>
        {
            row.ToTable("IndexDossierPageLinks");
            row.HasKey(x => new { x.RevisionId, x.Position });
            row.HasIndex(x => new { x.RevisionId, x.RecordingRevisionId }).IsUnique();
            row.HasOne<DossierRevisionRow>().WithMany().HasForeignKey(x => new { x.DossierId, x.RevisionId })
                .HasPrincipalKey(x => new { x.DossierId, x.RevisionId }).OnDelete(DeleteBehavior.Restrict);
            row.HasOne<DossierRecordingRevisionRow>().WithMany()
                .HasForeignKey(x => new { x.DossierId, x.RecordingRevisionId }).OnDelete(DeleteBehavior.Restrict);
            row.HasOne<DossierRecordingRow>().WithMany().HasForeignKey(x => new { x.DossierId, x.ParentPageId })
                .HasPrincipalKey(x => new { x.DossierId, x.RecordingId }).OnDelete(DeleteBehavior.Restrict);
        });

        model.Entity<DossierSourceRow>(row =>
        {
            row.ToTable("IndexDossierSources");
            row.HasKey(x => new { x.RevisionId, x.WorkspaceId, x.IndexKey, x.DocumentId });
            row.HasOne<DossierRevisionRow>().WithMany().HasForeignKey(x => x.RevisionId).OnDelete(DeleteBehavior.Restrict);
            row.HasOne<IndexDocumentRow>().WithMany().HasForeignKey(x => new { x.WorkspaceId, x.IndexKey, x.DocumentId })
                .OnDelete(DeleteBehavior.Restrict);
        });
    }
}

internal sealed record DossierRow(string DossierId, string WorkspaceId, string IndexKey);

internal sealed record DossierRecordingRow(string RecordingId, string DossierId);

internal sealed record DossierRecordingRevisionRow(string DossierId, string RecordingRevisionId, string RecordingId, string Title,
    string Markdown, string Embeds, DateTimeOffset CreatedAtUtc);

internal sealed record DossierStatementRevisionRow(string DossierId, string StatementRevisionId, string StatementId, string Markdown,
    string Sources, DateTimeOffset CreatedAtUtc);

internal sealed record DossierRevisionRow(string RevisionId, string DossierId, string MainRecordingRevisionId, int Sequence,
    string Title, string Description, string ExecutiveSummary, string RequestHash, DateTimeOffset? CreatedAtUtc);

internal sealed record DossierPageLinkRow(string RevisionId, int Position, string DossierId, string RecordingRevisionId,
    string WhenToRead, string? ParentPageId);

internal sealed record DossierSourceRow(string RevisionId, string WorkspaceId, string IndexKey, string DocumentId);
