using Epic.Index.Data.Sql.Rows;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Epic.Index.Data.Sql.Configurations;

/// <summary>
/// Binds each dossier to one index of its workspace.
/// </summary>
internal sealed class DossierConfiguration : IEntityTypeConfiguration<DossierRow>
{
    /// <inheritdoc/>
    public void Configure(EntityTypeBuilder<DossierRow> builder)
    {
        builder.ToTable("IndexDossiers");
        builder.HasKey(row => row.DossierId);
        builder.HasOne<IndexRow>().WithMany().HasForeignKey(row => new { row.WorkspaceId, row.IndexKey }).OnDelete(DeleteBehavior.Restrict);
    }
}
