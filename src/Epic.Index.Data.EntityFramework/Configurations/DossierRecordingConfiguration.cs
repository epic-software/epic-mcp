using Epic.Index.Data.EntityFramework.Rows;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Epic.Index.Data.EntityFramework.Configurations;

/// <summary>
/// Reserves each page identity for one dossier.
/// </summary>
internal sealed class DossierRecordingConfiguration : IEntityTypeConfiguration<DossierRecordingRow>
{
    /// <inheritdoc/>
    public void Configure(EntityTypeBuilder<DossierRecordingRow> builder)
    {
        builder.ToTable("IndexRecordings");
        builder.Property(row => row.DossierRowId).HasColumnName("DossierId");
        builder.HasKey(row => new { row.DossierRowId, row.RecordingId });
        builder.HasIndex(row => row.RecordingId);
        builder.HasOne<DossierRow>().WithMany().HasForeignKey(row => row.DossierRowId).OnDelete(DeleteBehavior.Restrict);
    }
}
