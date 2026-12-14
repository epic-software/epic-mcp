using Epic.Index.Data.EntityFramework.Rows;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Epic.Index.Data.EntityFramework.Configurations;

/// <summary>
/// Binds each dossier to one index of its workspace.
/// </summary>
internal sealed class DossierConfiguration : IEntityTypeConfiguration<DossierRow>
{
    /// <inheritdoc/>
    public void Configure(EntityTypeBuilder<DossierRow> builder)
    {
        builder.ToTable("IndexDossiers");
        builder.Property(row => row.DossierRowId).HasColumnName("DossierId");
        builder.Property(row => row.DossierId).HasColumnName("PublicId");
        builder.HasKey(row => row.DossierRowId);
        builder.HasIndex(row => new { row.WorkspaceId, row.DossierId }).IsUnique();

        // Serves the reference to the index and the pages of the dossiers of one index, ordered by public ID.
        builder.HasIndex(row => new { row.WorkspaceId, row.IndexKey, row.DossierId });
        builder.HasOne<IndexRow>().WithMany().HasForeignKey(row => new { row.WorkspaceId, row.IndexKey }).OnDelete(DeleteBehavior.Restrict);
    }
}
