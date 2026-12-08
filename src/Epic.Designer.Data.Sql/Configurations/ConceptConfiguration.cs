using Epic.Designer.Data.Sql.Rows;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Epic.Designer.Data.Sql.Configurations;

/// <summary>
/// Maps concepts and keeps one name per domain without regard to case.
/// </summary>
internal sealed class ConceptConfiguration : IEntityTypeConfiguration<ConceptRow>
{
    /// <inheritdoc/>
    public void Configure(EntityTypeBuilder<ConceptRow> builder)
    {
        builder.ToTable("DesignerConcepts");
        builder.HasKey(row => row.Id);
        builder.HasAlternateKey(row => new { row.DomainId, row.Id });
        builder.Property(row => row.Version).IsConcurrencyToken();
        builder.Property(row => row.Name).UseCollation("NOCASE");
        builder.Property<string>(DesignerNameKeys.Column).HasComputedColumnSql(DesignerNameKeys.Expression, stored: false);
        builder.HasIndex(nameof(ConceptRow.DomainId), DesignerNameKeys.Column).IsUnique();
        builder.HasOne<DomainRow>().WithMany().HasForeignKey(row => row.DomainId).OnDelete(DeleteBehavior.Restrict);
    }
}
