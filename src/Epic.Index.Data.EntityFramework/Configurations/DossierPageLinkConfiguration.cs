using Epic.Index.Data.EntityFramework.Rows;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Epic.Index.Data.EntityFramework.Configurations;

/// <summary>
/// Orders the subpages of a saved composition and keeps each page and parent inside its dossier, so stored links cannot cross subjects.
/// </summary>
internal sealed class DossierPageLinkConfiguration : IEntityTypeConfiguration<DossierPageLinkRow>
{
    /// <inheritdoc/>
    public void Configure(EntityTypeBuilder<DossierPageLinkRow> builder)
    {
        builder.ToTable("IndexDossierPageLinks");
        builder.Property(row => row.DossierRowId).HasColumnName("DossierId");
        builder.Property(row => row.RevisionRowId).HasColumnName("RevisionId");
        builder.HasKey(row => new { row.RevisionRowId, row.Position });
        builder.HasIndex(row => new { row.RevisionRowId, row.RecordingRevisionId }).IsUnique();
        builder.HasOne<DossierRevisionRow>().WithMany().HasForeignKey(row => new { row.DossierRowId, row.RevisionRowId })
            .HasPrincipalKey(revision => new { revision.DossierRowId, revision.RevisionRowId }).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne(row => row.Page).WithMany()
            .HasForeignKey(row => new { row.DossierRowId, row.RecordingRevisionId }).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<DossierRecordingRow>().WithMany().HasForeignKey(row => new { row.DossierRowId, row.ParentPageId })
            .HasPrincipalKey(page => new { page.DossierRowId, page.RecordingId }).OnDelete(DeleteBehavior.Restrict);
    }
}
