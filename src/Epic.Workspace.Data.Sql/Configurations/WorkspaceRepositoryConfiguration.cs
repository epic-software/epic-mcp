using Epic.Workspace.Data.Sql.Rows;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Epic.Workspace.Data.Sql.Configurations;

/// <summary>
/// Maps checkouts and rejects an assignment between a workspace and a repository of different organizations.
/// </summary>
internal sealed class WorkspaceRepositoryConfiguration : IEntityTypeConfiguration<WorkspaceRepositoryRow>
{
    /// <inheritdoc/>
    public void Configure(EntityTypeBuilder<WorkspaceRepositoryRow> builder)
    {
        builder.ToTable("WorkspaceRepositories");
        builder.HasKey(row => row.RepositoryId);
        builder.HasIndex(row => new { row.WorkspaceId, row.CheckoutNameKey }).IsUnique();
        builder.HasOne(row => row.Repository).WithMany()
            .HasForeignKey(row => new { row.RepositoryId, row.OrganizationId, row.WorkspaceId })
            .HasPrincipalKey(repository => new { repository.RepositoryId, repository.OrganizationId, repository.OwnerWorkspaceId })
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne(row => row.Workspace).WithMany(workspace => workspace.Checkouts)
            .HasForeignKey(row => new { row.WorkspaceId, row.OrganizationId })
            .HasPrincipalKey(workspace => new { workspace.WorkspaceId, workspace.OrganizationId })
            .OnDelete(DeleteBehavior.Restrict);
    }
}
