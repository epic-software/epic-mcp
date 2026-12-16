using Epic.Designer.Data.EntityFramework.Rows;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Epic.Designer.Data.EntityFramework.Configurations;

/// <summary>
/// Maps fields and keeps one name key per concept.
/// </summary>
internal sealed class FieldConfiguration : IEntityTypeConfiguration<FieldRow>
{
    /// <inheritdoc/>
    public void Configure(EntityTypeBuilder<FieldRow> builder)
    {
        builder.ToTable("DesignerFields");
        builder.HasKey(row => row.Id);
        builder.Property(row => row.Version).IsConcurrencyToken();
        builder.HasIndex(row => new { row.DomainId, row.ConceptId, row.NameKey }).IsUnique();
        builder.HasOne<ConceptRow>().WithMany().HasForeignKey(row => new { row.DomainId, row.ConceptId })
            .HasPrincipalKey(row => new { row.DomainId, row.Id }).OnDelete(DeleteBehavior.Restrict);
    }
}
