using Epic.Reviews;
using System.Text.Json;
using Epic.Reviews.Domain.PullRequests;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Epic.Reviews.Data.Sql;

/// <summary>
/// Gives the retained observation a stable local identity and enforces its canonical provider key.
/// </summary>
internal sealed class PullRequestConfiguration : IEntityTypeConfiguration<PullRequest>
{
    /// <summary>
    /// Names the catalog repository shadow key used to scope retained observations.
    /// </summary>
    internal const string RepositoryId = "RepositoryId";
    /// <summary>
    /// Names the canonical number or external-reference shadow key within provider repository scope.
    /// </summary>
    internal const string ProviderPrKey = "ProviderPrKey";
    /// <summary>
    /// Names the local retained observation key used by Finding and review membership relationships.
    /// </summary>
    internal const string PullRequestId = "PullRequestId";

    /// <inheritdoc/>
    public void Configure(EntityTypeBuilder<PullRequest> builder)
    {
        builder.ToTable("PullRequests", table => table.HasCheckConstraint("CK_PullRequests_Identity", """
            (Number IS NOT NULL AND Number > 0 AND ProviderPrKey = 'number:' || CAST(Number AS TEXT))
            OR (Number IS NULL AND ExternalReference IS NOT NULL AND length(trim(ExternalReference)) > 0
                AND ProviderPrKey = 'external:' || ExternalReference)
            """));
        builder.Ignore(x => x.Reference);
        builder.Ignore(x => x.Identity);
        builder.Property<string>(RepositoryId);
        builder.Property<string>(ProviderPrKey).IsRequired();
        builder.Property<string>(PullRequestId).ValueGeneratedNever();
        builder.HasKey(PullRequestId);
        builder.HasAlternateKey(RepositoryId, PullRequestId);
        builder.ComplexProperty(x => x.TargetRepository, repository =>
        {
            repository.IsRequired();
            repository.Property(x => x.Provider).HasColumnName("Provider");
            repository.Property(x => x.Organization).HasColumnName("ProviderOrganization");
            repository.Property(x => x.NativeRepositoryId).HasColumnName("NativeRepositoryId");
        });
        builder.HasIndex(RepositoryId, ProviderPrKey, "TargetRepository.Provider", "TargetRepository.Organization", "TargetRepository.NativeRepositoryId").IsUnique();
        builder.Property(x => x.Number);
        builder.Property(x => x.SourceRepository).HasConversion(
            value => JsonSerializer.Serialize(value, (JsonSerializerOptions?)null),
            value => JsonSerializer.Deserialize<PullRequestRepository>(value, (JsonSerializerOptions?)null));
        builder.Property(x => x.WebUrl).HasConversion(value => value!.AbsoluteUri, value => new Uri(value));
    }
}
