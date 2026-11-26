using Epic.Workspace.Data.Sql.Rows;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Epic.Workspace.Data.Sql.Configurations;

/// <summary>
/// Maps provider endpoints and keeps one endpoint per organization, provider and service address.
/// </summary>
internal sealed class ProviderConnectionConfiguration : IEntityTypeConfiguration<ProviderConnectionRow>
{
    /// <inheritdoc/>
    public void Configure(EntityTypeBuilder<ProviderConnectionRow> builder)
    {
        builder.ToTable("ProviderConnections", table => table.HasCheckConstraint("CK_ProviderConnections_Provider",
            "Provider IN ('GitHub', 'AzureDevOps')"));
        builder.HasKey(row => row.ConnectionId);
        builder.HasAlternateKey(row => new { row.ConnectionId, row.OrganizationId });
        builder.HasIndex(row => new { row.OrganizationId, row.Provider, row.ServiceUrl }).IsUnique();
    }
}
