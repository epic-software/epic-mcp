using Epic.Workspace.Data.Sql.Rows;
using Epic.Workspace.Data.Sql.StoredFormats;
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
            StoredRemoteProvider.Constraint));
        builder.Property(row => row.Provider).HasConversion<StoredRemoteProvider>();
        builder.HasKey(row => row.ConnectionId);
        builder.HasAlternateKey(row => new { row.ConnectionId, row.OrganizationId });
        builder.HasIndex(row => new { row.OrganizationId, row.Provider, row.ServiceUrl }).IsUnique();
    }
}
