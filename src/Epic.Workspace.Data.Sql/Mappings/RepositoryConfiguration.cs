using Epic.Workspace;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Epic.Workspace.Data.Sql;

/// <summary>
/// Supplies the local identity referenced by review artifacts and workspace assignments.
/// </summary>
internal sealed class RepositoryRow
{
    /// <summary>
    /// Keeps reviews and checkout assignments tied to the same local repository identity.
    /// </summary>
    public required string RepositoryId { get; init; }
    /// <summary>
    /// Qualifies membership relationships; an empty GUID string marks an observation-only reference.
    /// </summary>
    public required string OrganizationId { get; init; }
    /// <summary>
    /// Retains provenance independently of currently configured remotes.
    /// </summary>
    public required string Origin { get; init; }
    /// <summary>
    /// Provides an optional catalog label independent of the reserved checkout name.
    /// </summary>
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
