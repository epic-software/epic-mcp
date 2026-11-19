using Epic.Reviews.Data.Sql.Rows;
using Epic.Reviews.Data.Sql.StoredFormats;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Epic.Reviews.Data.Sql.Configurations;

/// <summary>
/// Maps retained pull request observations and enforces their canonical provider key.
/// </summary>
internal sealed class PullRequestConfiguration : IEntityTypeConfiguration<PullRequestRow>
{
    /// <inheritdoc/>
    public void Configure(EntityTypeBuilder<PullRequestRow> builder)
    {
        builder.ToTable("PullRequests", table => table.HasCheckConstraint("CK_PullRequests_Identity", """
            (Number IS NOT NULL AND Number > 0 AND ProviderPrKey = 'number:' || CAST(Number AS TEXT))
            OR (Number IS NULL AND ExternalReference IS NOT NULL AND length(trim(ExternalReference)) > 0
                AND ProviderPrKey = 'external:' || ExternalReference)
            """));
        builder.HasKey(row => row.PullRequestId);
        builder.Property(row => row.CreatedAtUtc).HasConversion<UtcTimestamp>();
        builder.Property(row => row.ClosedAtUtc).HasConversion<UtcTimestamp>();
        builder.Property(row => row.ObservedAtUtc).HasConversion<UtcTimestamp>();
        builder.Property(row => row.PullRequestId).ValueGeneratedNever();
        builder.HasAlternateKey(row => new { row.RepositoryId, row.PullRequestId });
        builder.HasIndex(row => new { row.RepositoryId, row.ProviderPrKey, row.Provider, row.ProviderOrganization, row.NativeRepositoryId }).IsUnique();
    }
}
