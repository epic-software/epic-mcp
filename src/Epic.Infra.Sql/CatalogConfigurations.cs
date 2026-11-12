using Epic.Labs.Workspace.Domain;
using Epic.Labs.Reviews.Domain.PullRequests;
using Epic.Infra.Sql.Findings;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Epic.Infra.Sql;

/// <summary>Retains the local workspace identity used to scope reads and writes.</summary>
internal sealed record WorkspaceRow(string WorkspaceId, string OrganizationId, string Code, string Name);

/// <summary>Retains a registered checkout and the organization that owns both ends.</summary>
internal sealed record WorkspaceRepositoryRow(string RepositoryId, string WorkspaceId, string OrganizationId,
    string CheckoutName, string CheckoutNameKey, string? CheckoutPath);

/// <summary>Records the user's review choice independently of the provider observation.</summary>
internal sealed record WorkspacePullRequestReviewRow(string PullRequestId);

/// <summary>Identifies a provider endpoint within a local organization.</summary>
internal sealed record ProviderConnectionRow(string ConnectionId, string OrganizationId, string Provider, string ServiceUrl);

/// <summary>Retains the ordered remotes known for a repository.</summary>
internal sealed record RepositoryRemoteRow(string RepositoryId, int Ordinal, string OrganizationId, string CloneUrl,
    string? ConnectionId, string? RepositoryLocator, RepositoryIdentity? ProviderIdentity);

/// <summary>Lets the same workspace code exist in different organizations.</summary>
internal sealed class WorkspaceConfiguration : IEntityTypeConfiguration<WorkspaceRow>
{
    /// <inheritdoc/>
    public void Configure(EntityTypeBuilder<WorkspaceRow> builder)
    {
        builder.ToTable("Workspaces");
        builder.HasKey(x => x.WorkspaceId);
        builder.HasAlternateKey(x => new { x.WorkspaceId, x.OrganizationId });
        builder.HasIndex(x => new { x.OrganizationId, x.Code }).IsUnique();
    }
}

/// <summary>Rejects checkout assignments between organizations.</summary>
internal sealed class WorkspaceRepositoryConfiguration : IEntityTypeConfiguration<WorkspaceRepositoryRow>
{
    /// <inheritdoc/>
    public void Configure(EntityTypeBuilder<WorkspaceRepositoryRow> builder)
    {
        builder.ToTable("WorkspaceRepositories");
        builder.HasKey(x => x.RepositoryId);
        builder.HasIndex(x => new { x.WorkspaceId, x.CheckoutNameKey }).IsUnique();
        builder.HasOne<RepositoryRow>().WithMany().HasForeignKey(x => new { x.RepositoryId, x.OrganizationId })
            .HasPrincipalKey(x => new { x.RepositoryId, x.OrganizationId }).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<WorkspaceRow>().WithMany().HasForeignKey(x => new { x.WorkspaceId, x.OrganizationId })
            .HasPrincipalKey(x => new { x.WorkspaceId, x.OrganizationId }).OnDelete(DeleteBehavior.Restrict);
    }
}

/// <summary>Keeps one explicit Workspace review per retained pull request.</summary>
internal sealed class WorkspacePullRequestReviewConfiguration : IEntityTypeConfiguration<WorkspacePullRequestReviewRow>
{
    /// <inheritdoc/>
    public void Configure(EntityTypeBuilder<WorkspacePullRequestReviewRow> builder)
    {
        builder.ToTable("WorkspacePullRequestReviews");
        builder.HasKey(x => x.PullRequestId);
        builder.HasOne<PullRequest>().WithOne().HasForeignKey<WorkspacePullRequestReviewRow>(x => x.PullRequestId);
    }
}

/// <summary>Protects provider endpoint identity and its local scope.</summary>
internal sealed class ProviderConnectionConfiguration : IEntityTypeConfiguration<ProviderConnectionRow>
{
    /// <inheritdoc/>
    public void Configure(EntityTypeBuilder<ProviderConnectionRow> builder)
    {
        builder.ToTable("ProviderConnections", table => table.HasCheckConstraint("CK_ProviderConnections_Provider",
            "Provider IN ('GitHub', 'AzureDevOps')"));
        builder.HasKey(x => x.ConnectionId);
        builder.HasAlternateKey(x => new { x.ConnectionId, x.OrganizationId });
        builder.HasIndex(x => new { x.OrganizationId, x.Provider, x.ServiceUrl }).IsUnique();
    }
}

/// <summary>Binds hosted remotes to a provider endpoint in the repository's organization.</summary>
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
        builder.HasKey(x => new { x.RepositoryId, x.Ordinal });
        builder.Property(x => x.ProviderIdentity).HasConversion(
            value => ReviewJson.Write(value), value => ReviewJson.Read<RepositoryIdentity>(value));
        builder.HasOne<RepositoryRow>().WithMany().HasForeignKey(x => new { x.RepositoryId, x.OrganizationId })
            .HasPrincipalKey(x => new { x.RepositoryId, x.OrganizationId }).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<ProviderConnectionRow>().WithMany().HasForeignKey(x => new { x.ConnectionId, x.OrganizationId })
            .HasPrincipalKey(x => new { x.ConnectionId, x.OrganizationId }).OnDelete(DeleteBehavior.Restrict);
    }
}
