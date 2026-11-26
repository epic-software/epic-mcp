using Epic.Workspace.Data.Sql.Rows;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Epic.Workspace.Data.Sql.Configurations;

/// <summary>
/// Maps remotes and binds a hosted remote to a provider endpoint in the organization of its repository.
/// </summary>
internal sealed class RepositoryRemoteConfiguration : IEntityTypeConfiguration<RepositoryRemoteRow>
{
    /// <inheritdoc/>
    public void Configure(EntityTypeBuilder<RepositoryRemoteRow> builder)
    {
        builder.ToTable("RepositoryRemotes", table =>
        {
            table.HasCheckConstraint("CK_RepositoryRemotes_Ordinal", "Ordinal >= 0");
            table.HasCheckConstraint("CK_RepositoryRemotes_HostedTarget", "(ConnectionId IS NULL) = (RepositoryLocator IS NULL)");
        });
        builder.HasKey(row => new { row.RepositoryId, row.Ordinal });
        builder.HasOne<RepositoryRow>().WithMany(repository => repository.Remotes)
            .HasForeignKey(row => new { row.RepositoryId, row.OrganizationId })
            .HasPrincipalKey(repository => new { repository.RepositoryId, repository.OrganizationId })
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<ProviderConnectionRow>().WithMany()
            .HasForeignKey(row => new { row.ConnectionId, row.OrganizationId })
            .HasPrincipalKey(connection => new { connection.ConnectionId, connection.OrganizationId })
            .OnDelete(DeleteBehavior.Restrict);
    }
}
