using Epic.Index.Data.EntityFramework.Rows;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Epic.Index.Data.EntityFramework.Configurations;

/// <summary>
/// Keeps each statement revision inside its dossier.
/// </summary>
internal sealed class DossierStatementRevisionConfiguration : IEntityTypeConfiguration<DossierStatementRevisionRow>
{
    /// <inheritdoc/>
    public void Configure(EntityTypeBuilder<DossierStatementRevisionRow> builder)
    {
        builder.ToTable("IndexStatementRevisions");
        builder.Property(row => row.DossierRowId).HasColumnName("DossierId");
        builder.HasKey(row => new { row.DossierRowId, row.StatementRevisionId });
        builder.HasOne<DossierRow>().WithMany().HasForeignKey(row => row.DossierRowId).OnDelete(DeleteBehavior.Restrict);
    }
}
