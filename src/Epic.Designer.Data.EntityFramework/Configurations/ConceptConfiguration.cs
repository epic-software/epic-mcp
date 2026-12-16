using Epic.Designer.Data.EntityFramework.Rows;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Epic.Designer.Data.EntityFramework.Configurations;

/// <summary>
/// Maps concepts and keeps one name key per domain.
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
        builder.HasIndex(row => new { row.DomainId, row.NameKey }).IsUnique();
        builder.HasOne<DomainRow>().WithMany().HasForeignKey(row => row.DomainId).OnDelete(DeleteBehavior.Restrict);
    }
}
