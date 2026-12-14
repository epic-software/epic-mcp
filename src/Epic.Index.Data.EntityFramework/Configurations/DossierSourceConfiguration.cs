using Epic.Index.Data.EntityFramework.Rows;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Epic.Index.Data.EntityFramework.Configurations;

/// <summary>
/// Attaches documents of an index to a saved composition, each one once.
/// </summary>
internal sealed class DossierSourceConfiguration : IEntityTypeConfiguration<DossierSourceRow>
{
    /// <inheritdoc/>
    public void Configure(EntityTypeBuilder<DossierSourceRow> builder)
    {
        builder.ToTable("IndexDossierSources");
        builder.Property(row => row.RevisionRowId).HasColumnName("RevisionId");
        builder.HasKey(row => new { row.RevisionRowId, row.WorkspaceId, row.IndexKey, row.DocumentId });
        builder.HasOne<DossierRevisionRow>().WithMany().HasForeignKey(row => row.RevisionRowId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne(row => row.Document).WithMany().HasForeignKey(row => new { row.WorkspaceId, row.IndexKey, row.DocumentId })
            .OnDelete(DeleteBehavior.Restrict);
    }
}
