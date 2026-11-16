using Epic.Index.Data.Sql.Rows;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Epic.Index.Data.Sql.Configurations;

/// <summary>
/// Orders the subpages of a saved composition and keeps each page and parent inside its dossier, so stored links cannot cross subjects.
/// </summary>
internal sealed class DossierPageLinkConfiguration : IEntityTypeConfiguration<DossierPageLinkRow>
{
    /// <inheritdoc/>
    public void Configure(EntityTypeBuilder<DossierPageLinkRow> builder)
    {
        builder.ToTable("IndexDossierPageLinks");
        builder.HasKey(row => new { row.RevisionId, row.Position });
        builder.HasIndex(row => new { row.RevisionId, row.RecordingRevisionId }).IsUnique();
        builder.HasOne<DossierRevisionRow>().WithMany().HasForeignKey(row => new { row.DossierId, row.RevisionId })
            .HasPrincipalKey(revision => new { revision.DossierId, revision.RevisionId }).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<DossierRecordingRevisionRow>().WithMany()
            .HasForeignKey(row => new { row.DossierId, row.RecordingRevisionId }).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<DossierRecordingRow>().WithMany().HasForeignKey(row => new { row.DossierId, row.ParentPageId })
            .HasPrincipalKey(page => new { page.DossierId, page.RecordingId }).OnDelete(DeleteBehavior.Restrict);
    }
}
