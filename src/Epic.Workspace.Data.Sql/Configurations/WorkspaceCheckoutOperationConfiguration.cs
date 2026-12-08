using Epic.Workspace.Data.Sql.Rows;
using Epic.Workspace.Data.Sql.StoredFormats;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Epic.Workspace.Data.Sql.Configurations;

/// <summary>
/// Maps checkout operations, keeps one per checkout name key in a workspace, and rejects an operation
/// whose workspace belongs to another organization.
/// </summary>
internal sealed class WorkspaceCheckoutOperationConfiguration : IEntityTypeConfiguration<WorkspaceCheckoutOperationRow>
{
    /// <inheritdoc/>
    public void Configure(EntityTypeBuilder<WorkspaceCheckoutOperationRow> builder)
    {
        builder.ToTable("WorkspaceCheckoutOperations", table => table.HasCheckConstraint("CK_WorkspaceCheckoutOperations_Kind",
            StoredCheckoutOperationKind.Constraint));
        builder.HasKey(row => row.OperationId);
        builder.Property(row => row.Kind).HasConversion<StoredCheckoutOperationKind>();
        builder.HasIndex(row => new { row.WorkspaceId, row.CheckoutNameKey }).IsUnique();
        builder.HasOne<WorkspaceRow>().WithMany()
            .HasForeignKey(row => new { row.WorkspaceId, row.OrganizationId })
            .HasPrincipalKey(workspace => new { workspace.WorkspaceId, workspace.OrganizationId })
            .OnDelete(DeleteBehavior.Restrict);
    }
}
