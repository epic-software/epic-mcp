using Epic.Workspace.Data.Sql.Rows;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Epic.Workspace.Data.Sql.Configurations;

/// <summary>
/// Maps recent selections and gives every host account one row that goes with its workspace.
/// </summary>
internal sealed class WorkspaceRecentSelectionConfiguration : IEntityTypeConfiguration<WorkspaceRecentSelectionRow>
{
    /// <inheritdoc/>
    public void Configure(EntityTypeBuilder<WorkspaceRecentSelectionRow> builder)
    {
        builder.ToTable("WorkspaceRecentSelections", table =>
            table.HasCheckConstraint("CK_WorkspaceRecentSelections_Authority", "length(Authority) <= 256"));
        builder.HasKey(row => new { row.OrganizationId, row.Authority });
        // A selection is a preference and no record: it must not keep its workspace from being removed.
        builder.HasOne<WorkspaceRow>().WithMany()
            .HasForeignKey(row => new { row.WorkspaceId, row.OrganizationId })
            .HasPrincipalKey(workspace => new { workspace.WorkspaceId, workspace.OrganizationId })
            .OnDelete(DeleteBehavior.Cascade);
    }
}
