using Epic.Designer.Data.EntityFramework.Rows;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Epic.Designer.Data.EntityFramework.Configurations;

/// <summary>
/// Maps work item references and keeps one reference per external work item in a workspace.
/// </summary>
internal sealed class WorkItemReferenceConfiguration : IEntityTypeConfiguration<WorkItemReferenceRow>
{
    /// <inheritdoc/>
    public void Configure(EntityTypeBuilder<WorkItemReferenceRow> builder)
    {
        builder.ToTable("DesignerWorkItemReferences");
        builder.HasKey(row => new { row.WorkspaceId, row.Id });
        builder.HasIndex(row => new { row.WorkspaceId, row.ProviderConnectionId, row.ExternalId }).IsUnique();
    }
}
