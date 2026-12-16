using Epic.Designer.Data.EntityFramework.Rows;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Epic.Designer.Data.EntityFramework.Configurations;

/// <summary>
/// Maps requirement work item links and keeps the requirement and the reference in one workspace.
/// </summary>
internal sealed class RequirementWorkItemConfiguration : IEntityTypeConfiguration<RequirementWorkItemRow>
{
    /// <inheritdoc/>
    public void Configure(EntityTypeBuilder<RequirementWorkItemRow> builder)
    {
        builder.ToTable("DesignerRequirementWorkItems");
        builder.HasKey(row => new { row.WorkspaceId, row.RequirementId, row.WorkItemReferenceId });
        builder.HasOne<RequirementRow>().WithMany().HasForeignKey(row => new { row.WorkspaceId, row.RequirementId })
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<WorkItemReferenceRow>().WithMany().HasForeignKey(row => new { row.WorkspaceId, row.WorkItemReferenceId })
            .OnDelete(DeleteBehavior.Restrict);
    }
}
