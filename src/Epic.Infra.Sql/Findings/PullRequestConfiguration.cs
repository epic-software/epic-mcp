using System.Text.Json;
using Epic.Domain.Reviews.PullRequest;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Epic.Infra.Sql.Findings;

/// <summary>Maps the observed pull request while keeping the local repository key in storage.</summary>
internal sealed class PullRequestConfiguration : IEntityTypeConfiguration<PullRequest>
{
    /// <summary>Identifies the local repository that owns the observation.</summary>
    internal const string RepositoryKey = "RepositoryKey";

    /// <summary>Stores the computed provider reference for foreign keys.</summary>
    internal const string StoredReference = "StoredReference";

    /// <inheritdoc/>
    public void Configure(EntityTypeBuilder<PullRequest> builder)
    {
        builder.ToTable("pull_requests", table => table.HasCheckConstraint("ck_pull_request_identity",
            "(number IS NOT NULL AND number > 0) OR (number IS NULL AND external_reference IS NOT NULL AND length(trim(external_reference)) > 0)"));
        builder.Ignore(x => x.Reference);
        builder.Property<string>(RepositoryKey);
        builder.Property<string>(StoredReference).HasColumnName("reference");
        builder.HasKey(RepositoryKey, StoredReference);
        builder.ComplexProperty(x => x.TargetRepository, repository =>
        {
            repository.IsRequired();
            repository.Property(x => x.Provider).HasColumnName("provider");
            repository.Property(x => x.Organization).HasColumnName("organization");
            repository.Property(x => x.NativeRepositoryId).HasColumnName("native_repository_id");
        });
        builder.HasIndex("TargetRepository.Provider", "TargetRepository.Organization", "TargetRepository.NativeRepositoryId", StoredReference)
            .HasDatabaseName("IX_pull_requests_provider_organization_native_repository_id_reference").IsUnique();

        builder.Property(x => x.Number);
        builder.Property(x => x.SourceRepository).HasConversion(
            value => JsonSerializer.Serialize(value, (JsonSerializerOptions?)null),
            value => JsonSerializer.Deserialize<RepositoryIdentity>(value, (JsonSerializerOptions?)null));
        builder.Property(x => x.WebUrl).HasConversion(
            value => value!.AbsoluteUri,
            value => new Uri(value));
    }
}
