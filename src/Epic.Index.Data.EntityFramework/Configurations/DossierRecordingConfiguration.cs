using Epic.Index.Data.EntityFramework.Constraints;
using Epic.Index.Data.EntityFramework.Rows;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Epic.Index.Data.EntityFramework.Configurations;

/// <summary>
/// Reserves each page identity for one dossier of a workspace.
/// </summary>
internal sealed class DossierRecordingConfiguration : IEntityTypeConfiguration<DossierRecordingRow>
{
    /// <inheritdoc/>
    public void Configure(EntityTypeBuilder<DossierRecordingRow> builder)
    {
        builder.ToTable(PageOwnerIndex.Table);
        builder.Property(row => row.DossierRowId).HasColumnName("DossierId");
        builder.HasKey(row => new { row.DossierRowId, row.RecordingId });

        // A page belongs to one dossier of a workspace, whichever write adds it. The index also finds the owner of a page.
        builder.HasIndex(row => new { row.WorkspaceId, row.RecordingId }).IsUnique().HasDatabaseName(PageOwnerIndex.Name);
        builder.HasOne<DossierRow>().WithMany().HasForeignKey(row => row.DossierRowId).OnDelete(DeleteBehavior.Restrict);
    }
}
