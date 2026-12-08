using Epic.Workspace.Data.Sql.Rows;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Epic.Workspace.Data.Sql.Configurations;

/// <summary>
/// Lets only one publication hold a checkout name or verified origin at a time.
/// </summary>
internal sealed class WorkspaceCheckoutLinkConfiguration : IEntityTypeConfiguration<WorkspaceCheckoutLinkRow>
{
    /// <inheritdoc />
    public void Configure(EntityTypeBuilder<WorkspaceCheckoutLinkRow> builder)
    {
        builder.ToTable("WorkspaceCheckoutLinks");
        builder.HasKey(row => row.LinkId);
        builder.HasIndex(row => new { row.WorkspaceId, row.CheckoutNameKey }).IsUnique();
        builder.HasIndex(row => new { row.OrganizationId, row.ConnectionId, row.Provider, row.NativeRepositoryId }).IsUnique();
        builder.HasOne<WorkspaceRow>().WithMany()
            .HasForeignKey(row => new { row.WorkspaceId, row.OrganizationId })
            .HasPrincipalKey(workspace => new { workspace.WorkspaceId, workspace.OrganizationId })
            .OnDelete(DeleteBehavior.Restrict);
    }
}
