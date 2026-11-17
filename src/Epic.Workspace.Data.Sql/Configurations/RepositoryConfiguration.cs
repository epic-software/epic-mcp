using Epic.Workspace.Data.Sql.Rows;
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
            "Origin IN ('Unknown', 'Local', 'GitHub', 'AzureDevOps')"));
        builder.HasKey(row => row.RepositoryId);
        builder.HasAlternateKey(row => new { row.RepositoryId, row.OrganizationId });
    }
}
