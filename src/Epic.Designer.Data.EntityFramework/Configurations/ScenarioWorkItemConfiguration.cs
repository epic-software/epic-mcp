using Epic.Designer.Data.EntityFramework.Rows;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Epic.Designer.Data.EntityFramework.Configurations;

/// <summary>
/// Maps scenario work item links and keeps the scenario and the reference inside one workspace.
/// </summary>
internal sealed class ScenarioWorkItemConfiguration : IEntityTypeConfiguration<ScenarioWorkItemRow>
{
    /// <inheritdoc/>
    public void Configure(EntityTypeBuilder<ScenarioWorkItemRow> builder)
    {
        builder.ToTable("DesignerScenarioWorkItems");
        builder.HasKey(row => new { row.WorkspaceId, row.DomainId, row.ScenarioId, row.WorkItemReferenceId });
        builder.HasOne<ScenarioRow>().WithMany().HasForeignKey(row => new { row.WorkspaceId, row.DomainId, row.ScenarioId })
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<WorkItemReferenceRow>().WithMany().HasForeignKey(row => new { row.WorkspaceId, row.WorkItemReferenceId })
            .OnDelete(DeleteBehavior.Restrict);
    }
}
