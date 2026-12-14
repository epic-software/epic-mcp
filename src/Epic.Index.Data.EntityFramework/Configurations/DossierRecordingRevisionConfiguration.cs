using Epic.Index.Data.EntityFramework.Rows;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Epic.Index.Data.EntityFramework.Configurations;

/// <summary>
/// Keeps each page revision inside the dossier that owns its page.
/// </summary>
internal sealed class DossierRecordingRevisionConfiguration : IEntityTypeConfiguration<DossierRecordingRevisionRow>
{
    /// <inheritdoc/>
    public void Configure(EntityTypeBuilder<DossierRecordingRevisionRow> builder)
    {
        builder.ToTable("IndexRecordingRevisions");
        builder.Property(row => row.DossierRowId).HasColumnName("DossierId");
        builder.HasKey(row => new { row.DossierRowId, row.RecordingRevisionId });
        builder.HasOne<DossierRecordingRow>().WithMany().HasForeignKey(row => new { row.DossierRowId, row.RecordingId })
            .HasPrincipalKey(page => new { page.DossierRowId, page.RecordingId }).OnDelete(DeleteBehavior.Restrict);
    }
}
