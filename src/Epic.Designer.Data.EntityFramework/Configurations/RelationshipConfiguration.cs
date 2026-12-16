using Epic.Designer.Data.EntityFramework.Rows;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Epic.Designer.Data.EntityFramework.Configurations;

/// <summary>
/// Maps concept relationships and keeps both ends inside the domain of the relationship.
/// </summary>
internal sealed class RelationshipConfiguration : IEntityTypeConfiguration<RelationshipRow>
{
    /// <inheritdoc/>
    public void Configure(EntityTypeBuilder<RelationshipRow> builder)
    {
        builder.ToTable("DesignerConceptRelationships", table =>
            table.HasCheckConstraint("CK_DesignerConceptRelationships_Kind", "Kind IN ('Contains','References')"));
        builder.HasKey(row => new { row.DomainId, row.SourceId, row.Role });
        builder.HasOne<ConceptRow>().WithMany().HasForeignKey(row => new { row.DomainId, row.SourceId })
            .HasPrincipalKey(row => new { row.DomainId, row.Id }).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<ConceptRow>().WithMany().HasForeignKey(row => new { row.DomainId, row.TargetId })
            .HasPrincipalKey(row => new { row.DomainId, row.Id }).OnDelete(DeleteBehavior.Restrict);
    }
}
