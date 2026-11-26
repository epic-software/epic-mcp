using Epic.Index.Data.Sql.Rows;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Epic.Index.Data.Sql.Configurations;

/// <summary>
/// Keeps each statement revision inside its dossier.
/// </summary>
internal sealed class DossierStatementRevisionConfiguration : IEntityTypeConfiguration<DossierStatementRevisionRow>
{
    /// <inheritdoc/>
    public void Configure(EntityTypeBuilder<DossierStatementRevisionRow> builder)
    {
        builder.ToTable("IndexStatementRevisions");
        builder.HasKey(row => new { row.DossierId, row.StatementRevisionId });
        builder.HasOne<DossierRow>().WithMany().HasForeignKey(row => row.DossierId).OnDelete(DeleteBehavior.Restrict);
    }
}
