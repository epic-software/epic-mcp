using Epic.Index.Data.EntityFramework.Rows;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Epic.Index.Data.EntityFramework.Configurations;

/// <summary>
/// Numbers the revisions of a dossier and pins each entry page to a page revision of the same dossier.
/// </summary>
internal sealed class DossierRevisionConfiguration : IEntityTypeConfiguration<DossierRevisionRow>
{
    /// <inheritdoc/>
    public void Configure(EntityTypeBuilder<DossierRevisionRow> builder)
    {
        builder.ToTable("IndexDossierRevisions");
        builder.Property(row => row.RevisionRowId).HasColumnName("RevisionId");
        builder.Property(row => row.RevisionId).HasColumnName("PublicId");
        builder.Property(row => row.DossierRowId).HasColumnName("DossierId");
        builder.HasKey(row => row.RevisionRowId);
        builder.HasAlternateKey(row => new { row.DossierRowId, row.RevisionRowId });
        builder.HasIndex(row => new { row.DossierRowId, row.Sequence }).IsUnique();
        builder.HasIndex(row => new { row.WorkspaceId, row.RevisionId }).IsUnique();
        builder.HasOne(row => row.Dossier).WithMany()
            .HasForeignKey(row => new { row.DossierRowId, row.WorkspaceId })
            .HasPrincipalKey(dossier => new { dossier.DossierRowId, dossier.WorkspaceId }).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne(row => row.MainPage).WithMany()
            .HasForeignKey(row => new { row.DossierRowId, row.MainRecordingRevisionId }).OnDelete(DeleteBehavior.Restrict);
    }
}
