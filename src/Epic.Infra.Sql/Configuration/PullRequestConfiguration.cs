using System.Text.Json;
using Epic.Labs.Reviews.Domain.PullRequests;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Epic.Infra.Sql.Findings;

/// <summary>
/// Gives the retained observation a stable local identity and enforces its canonical provider key.
/// </summary>
internal sealed class PullRequestConfiguration : IEntityTypeConfiguration<PullRequest>
{
    internal const string RepositoryId = "RepositoryId";
    internal const string ProviderPrKey = "ProviderPrKey";
    private const string ProviderRepositoryKey = "ProviderRepositoryKey";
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
        builder.Property<string>(ProviderRepositoryKey)
            .HasComputedColumnSql("json_array(Provider, ProviderOrganization, NativeRepositoryId)", stored: false)
            .IsRequired();
        builder.HasIndex(RepositoryId, ProviderPrKey, ProviderRepositoryKey).IsUnique();
        builder.HasOne<RepositoryRow>().WithMany().HasForeignKey(RepositoryId).OnDelete(DeleteBehavior.Restrict);
        builder.ComplexProperty(x => x.TargetRepository, repository =>
        {
            repository.IsRequired();
            repository.Property(x => x.Provider).HasColumnName("Provider");
            repository.Property(x => x.Organization).HasColumnName("ProviderOrganization");
            repository.Property(x => x.NativeRepositoryId).HasColumnName("NativeRepositoryId");
        });
        builder.Property(x => x.Number);
        builder.Property(x => x.SourceRepository).HasConversion(
            value => JsonSerializer.Serialize(value, (JsonSerializerOptions?)null),
            value => JsonSerializer.Deserialize<PullRequestRepository>(value, (JsonSerializerOptions?)null));
        builder.Property(x => x.WebUrl).HasConversion(value => value!.AbsoluteUri, value => new Uri(value));
    }
}
