using Epic.Designer.Data.Sql.Rows;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Epic.Designer.Data.Sql.Configurations;

/// <summary>
/// Maps fields and keeps one name per concept without regard to case.
/// </summary>
internal sealed class FieldConfiguration : IEntityTypeConfiguration<FieldRow>
{
    /// <inheritdoc/>
    public void Configure(EntityTypeBuilder<FieldRow> builder)
    {
        builder.ToTable("DesignerFields");
        builder.HasKey(row => row.Id);
        builder.Property(row => row.Version).IsConcurrencyToken();
        builder.Property(row => row.Name).UseCollation("NOCASE");
        builder.Property<string>(DesignerNameKeys.Column).HasComputedColumnSql(DesignerNameKeys.Expression, stored: false);
        builder.HasIndex(nameof(FieldRow.DomainId), nameof(FieldRow.ConceptId), DesignerNameKeys.Column).IsUnique();
        builder.HasOne<ConceptRow>().WithMany().HasForeignKey(row => new { row.DomainId, row.ConceptId })
            .HasPrincipalKey(row => new { row.DomainId, row.Id }).OnDelete(DeleteBehavior.Restrict);
    }
}
