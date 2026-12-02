using Epic.Index.Data.Sql.Rows;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Epic.Index.Data.Sql.Configurations;

/// <summary>
/// Reserves each page identity for one dossier.
/// </summary>
internal sealed class DossierRecordingConfiguration : IEntityTypeConfiguration<DossierRecordingRow>
{
    /// <inheritdoc/>
    public void Configure(EntityTypeBuilder<DossierRecordingRow> builder)
    {
        builder.ToTable("IndexRecordings");
        builder.HasKey(row => row.RecordingId);
        builder.HasAlternateKey(row => new { row.DossierId, row.RecordingId });
        builder.HasOne<DossierRow>().WithMany().HasForeignKey(row => row.DossierId).OnDelete(DeleteBehavior.Restrict);
    }
}
