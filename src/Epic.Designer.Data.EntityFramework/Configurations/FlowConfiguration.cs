using Epic.Designer.Data.EntityFramework.Rows;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Epic.Designer.Data.EntityFramework.Configurations;

/// <summary>
/// Maps process flows and keeps a position exactly on the flows that have a parent.
/// </summary>
internal sealed class FlowConfiguration : IEntityTypeConfiguration<FlowRow>
{
    /// <inheritdoc/>
    public void Configure(EntityTypeBuilder<FlowRow> builder)
    {
        builder.ToTable("DesignerProcessFlows", table => table.HasCheckConstraint("CK_DesignerProcessFlows_Position",
            "(ParentFlowId IS NULL AND Position IS NULL) OR (ParentFlowId IS NOT NULL AND Position IS NOT NULL AND Position >= 0 AND ParentFlowId <> Id)"));
        builder.HasKey(row => new { row.WorkspaceId, row.DomainId, row.Id });
        builder.Property(row => row.StructureVersion).IsConcurrencyToken();
        builder.HasOne<DomainRow>().WithMany().HasForeignKey(row => new { row.WorkspaceId, row.DomainId })
            .HasPrincipalKey(row => new { row.WorkspaceId, row.Id }).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<FlowRow>().WithMany().HasForeignKey(row => new { row.WorkspaceId, row.DomainId, row.ParentFlowId })
            .OnDelete(DeleteBehavior.Restrict);
    }
}
