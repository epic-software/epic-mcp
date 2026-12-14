using Epic.Workspace.Data.Sql.Rows;
using Epic.Workspace.Data.Sql.StoredFormats;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Epic.Workspace.Data.Sql.Configurations;

/// <summary>
/// Maps repositories and keeps their membership scoped to the owning organization.
/// </summary>
internal sealed class RepositoryConfiguration : IEntityTypeConfiguration<RepositoryRow>
{
    /// <inheritdoc/>
    public void Configure(EntityTypeBuilder<RepositoryRow> builder)
    {
        builder.ToTable("Repositories", table => table.HasCheckConstraint("CK_Repositories_Origin",
            StoredRepositoryOrigin.Constraint));
        builder.Property(row => row.Origin).HasConversion<StoredRepositoryOrigin>();
        builder.HasKey(row => row.RepositoryId);
        builder.HasAlternateKey(row => new { row.RepositoryId, row.OrganizationId });
        builder.HasOne<WorkspaceRow>().WithMany()
            .HasForeignKey(row => new { row.OwnerWorkspaceId, row.OrganizationId })
            .HasPrincipalKey(workspace => new { workspace.WorkspaceId, workspace.OrganizationId })
            .OnDelete(DeleteBehavior.Restrict);
    }
}
