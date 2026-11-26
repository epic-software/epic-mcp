using Epic.Index.Data.Sql.Rows;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Epic.Index.Data.Sql.Configurations;

/// <summary>
/// Keeps each page revision inside the dossier that owns its page.
/// </summary>
internal sealed class DossierRecordingRevisionConfiguration : IEntityTypeConfiguration<DossierRecordingRevisionRow>
{
    /// <inheritdoc/>
    public void Configure(EntityTypeBuilder<DossierRecordingRevisionRow> builder)
    {
        builder.ToTable("IndexRecordingRevisions");
        builder.HasKey(row => new { row.DossierId, row.RecordingRevisionId });
        builder.HasOne<DossierRecordingRow>().WithMany().HasForeignKey(row => new { row.DossierId, row.RecordingId })
            .HasPrincipalKey(page => new { page.DossierId, page.RecordingId }).OnDelete(DeleteBehavior.Restrict);
    }
}
