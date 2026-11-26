using Epic.Workspace.Data.Sql.Rows;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Epic.Workspace.Data.Sql.Configurations;

/// <summary>
/// Maps context bindings and gives concurrent link requests one binding per external context.
/// </summary>
internal sealed class WorkspaceContextBindingConfiguration : IEntityTypeConfiguration<WorkspaceContextBindingRow>
{
    /// <inheritdoc/>
    public void Configure(EntityTypeBuilder<WorkspaceContextBindingRow> builder)
    {
        builder.ToTable("WorkspaceContextBindings", table =>
        {
            table.HasCheckConstraint("CK_WorkspaceContextBindings_Scope", "Scope IN ('thread', 'project')");
            table.HasCheckConstraint("CK_WorkspaceContextBindings_Authority", "length(Authority) BETWEEN 1 AND 256");
            table.HasCheckConstraint("CK_WorkspaceContextBindings_ExternalId", "length(ExternalId) BETWEEN 1 AND 512");
        });
        builder.HasKey(row => new { row.OrganizationId, row.Authority, row.Scope, row.ExternalId });
        builder.HasOne<WorkspaceRow>().WithMany()
            .HasForeignKey(row => new { row.WorkspaceId, row.OrganizationId })
            .HasPrincipalKey(workspace => new { workspace.WorkspaceId, workspace.OrganizationId })
            .OnDelete(DeleteBehavior.Restrict);
    }
}
