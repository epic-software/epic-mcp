using Epic.Index.Data.Sql.Rows;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Epic.Index.Data.Sql.Configurations;

/// <summary>
/// Numbers the revisions of a dossier and pins each entry page to a page revision of the same dossier.
/// </summary>
internal sealed class DossierRevisionConfiguration : IEntityTypeConfiguration<DossierRevisionRow>
{
    /// <inheritdoc/>
    public void Configure(EntityTypeBuilder<DossierRevisionRow> builder)
    {
        builder.ToTable("IndexDossierRevisions");
        builder.HasKey(row => row.RevisionId);
        builder.HasAlternateKey(row => new { row.DossierId, row.RevisionId });
        builder.HasIndex(row => new { row.DossierId, row.Sequence }).IsUnique();
        builder.HasOne<DossierRow>().WithMany().HasForeignKey(row => row.DossierId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<DossierRecordingRevisionRow>().WithMany()
            .HasForeignKey(row => new { row.DossierId, row.MainRecordingRevisionId }).OnDelete(DeleteBehavior.Restrict);
    }
}
