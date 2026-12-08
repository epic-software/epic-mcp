using Epic.Workspace.Data.Sql.Rows;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Epic.Workspace.Data.Sql.Configurations;

/// <summary>
/// Keeps deletion recovery tied to its owning workspace.
/// </summary>
internal sealed class WorkspaceCheckoutDeletionConfiguration : IEntityTypeConfiguration<WorkspaceCheckoutDeletionRow>
{
    /// <inheritdoc />
    public void Configure(EntityTypeBuilder<WorkspaceCheckoutDeletionRow> builder)
    {
        builder.ToTable("WorkspaceCheckoutDeletions");
        builder.HasKey(row => row.DeletionId);
        builder.Property(row => row.CheckoutName).IsRequired();
        builder.Property(row => row.Folder).IsRequired();
        builder.Property(row => row.Moves).IsRequired();
        builder.Property(row => row.Released);
        builder.HasOne<WorkspaceRow>().WithMany()
            .HasForeignKey(row => new { row.WorkspaceId, row.OrganizationId })
            .HasPrincipalKey(workspace => new { workspace.WorkspaceId, workspace.OrganizationId })
            .OnDelete(DeleteBehavior.Restrict);
    }
}
