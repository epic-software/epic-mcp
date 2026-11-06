using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Epic.Infra.Sql.Findings;

/// <summary>
/// Supplies the local identity referenced by review artifacts and workspace assignments.
/// </summary>
internal sealed class RepositoryRow
{
    public required string RepositoryId { get; init; }
    public required string OrganizationId { get; init; }
    public required string Origin { get; init; }
    public string? ShortName { get; init; }
}

/// <summary>
/// Keeps repository membership scoped to the owning organization.
/// </summary>
internal sealed class RepositoryConfiguration : IEntityTypeConfiguration<RepositoryRow>
{
    /// <inheritdoc/>
    public void Configure(EntityTypeBuilder<RepositoryRow> builder)
    {
        builder.ToTable("Repositories", table => table.HasCheckConstraint("CK_Repositories_Origin",
            "Origin IN ('Unknown', 'Local', 'GitHub', 'AzureDevOps')"));
        builder.HasKey(x => x.RepositoryId);
        builder.HasAlternateKey(x => new { x.RepositoryId, x.OrganizationId });
    }
}
