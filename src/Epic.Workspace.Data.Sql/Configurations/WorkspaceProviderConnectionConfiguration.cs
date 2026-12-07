using Epic.Workspace.Data.Sql.Rows;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Epic.Workspace.Data.Sql.Configurations;

/// <summary>
/// Maps the provider endpoints a workspace uses and rejects a link between a workspace and an endpoint of
/// different organizations.
/// </summary>
internal sealed class WorkspaceProviderConnectionConfiguration : IEntityTypeConfiguration<WorkspaceProviderConnectionRow>
{
    /// <inheritdoc/>
    public void Configure(EntityTypeBuilder<WorkspaceProviderConnectionRow> builder)
    {
        builder.ToTable("WorkspaceProviderConnections");
        builder.HasKey(row => new { row.WorkspaceId, row.ConnectionId });
        builder.HasOne<WorkspaceRow>().WithMany()
            .HasForeignKey(row => new { row.WorkspaceId, row.OrganizationId })
            .HasPrincipalKey(workspace => new { workspace.WorkspaceId, workspace.OrganizationId })
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<ProviderConnectionRow>().WithMany()
            .HasForeignKey(row => new { row.ConnectionId, row.OrganizationId })
            .HasPrincipalKey(connection => new { connection.ConnectionId, connection.OrganizationId })
            .OnDelete(DeleteBehavior.Restrict);
    }
}
