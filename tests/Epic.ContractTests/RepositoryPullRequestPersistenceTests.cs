using System.Text.Json;
using Epic.Contracts;
using Epic.Domain.Reviews.PullRequest;
using Epic.Infra.Sql;
using Epic.Infra.Sql.Findings;
using Epic.Labs.Workspace;
using Epic.Labs.Workspace.Persistence;
using Epic.Ports;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Epic.ContractTests;

[Trait("Requirement", "labs-workspace-pull-requests")]
public sealed class RepositoryPullRequestPersistenceTests
{
    [Fact]
    public async Task Browse_IsReadOnlyAndReviewRetainsExactlyOneRequestAcrossRetriesAndRestart()
    {
        using var directory = new TemporaryDirectory();
        var database = Path.Combine(directory.Path, "epic.db");
        await EpicDatabaseMigrator.ApplyAsync(database);
        var id = await RegisterAsync(database);
        var store = new RepositoryReviewStore(database);
        var source = new Source();
        var service = new RepositoryPullRequests(store, new Origin(), source);
        var catalog = Assert.Single(await service.ListAsync(CancellationToken.None));
        Assert.Equal(2, catalog.PullRequests.Length);
        Assert.All(catalog.PullRequests, pull => Assert.False(pull.IsLocal));
        await using (var db = EpicDbContextFactory.Create(database))
            Assert.Empty(await db.Set<PullRequest>().ToListAsync());

        var local = await service.ReviewAsync(id, 42, CancellationToken.None);
        Assert.True(local.IsLocal);
        await service.ReviewAsync(id, 42, CancellationToken.None);
        await using (var db = EpicDbContextFactory.Create(database))
        {
            var retained = Assert.Single(await db.Set<PullRequest>().ToListAsync());
            Assert.Equal(42, retained.Number);
            Assert.Equal("native-repository", retained.TargetRepository.NativeRepositoryId);
            Assert.Equal("refs/heads/fix", retained.SourceRefName);
        }

        var restarted = new RepositoryPullRequests(new RepositoryReviewStore(database), new Origin(), source);
        var reloaded = Assert.Single(await restarted.ListAsync(CancellationToken.None));
        Assert.True(reloaded.PullRequests.Single(x => x.Number == 42).IsLocal);
        Assert.False(reloaded.PullRequests.Single(x => x.Number == 7).IsLocal);
        var json = JsonSerializer.SerializeToElement(reloaded, JsonSerializerOptions.Web);
        Assert.All(json.GetProperty("pullRequests").EnumerateArray(), pull => Assert.False(pull.TryGetProperty("findings", out _)));

        source.Fail = true;
        var failed = Assert.Single(await restarted.ListAsync(CancellationToken.None));
        Assert.NotNull(failed.LoadError);
        Assert.Empty(failed.PullRequests);
        await Assert.ThrowsAsync<PullRequestAccessException>(() => restarted.ReviewAsync(id, 7, CancellationToken.None));
        await using var final = EpicDbContextFactory.Create(database);
        Assert.Equal(1, await final.Set<PullRequest>().CountAsync());
    }

    [Fact]
    public async Task Membership_ExcludesOtherOrganizationsAndRejectsUnregisteredImports()
    {
        using var directory = new TemporaryDirectory();
        var database = Path.Combine(directory.Path, "epic.db");
        await EpicDatabaseMigrator.ApplyAsync(database);
        var id = await RegisterAsync(database, Guid.NewGuid());
        var store = new RepositoryReviewStore(database);
        Assert.Empty(await store.ListAsync(CancellationToken.None));
        await Assert.ThrowsAsync<PullRequestAccessException>(() => store.RetainAsync(id, Source.Pull(42), CancellationToken.None));
        await using var db = EpicDbContextFactory.Create(database);
        Assert.Empty(await db.Set<PullRequest>().ToListAsync());
    }

    private static async Task<string> RegisterAsync(string database, Guid? organizationId = null)
    {
        var organization = (organizationId ?? WorkspaceRegistration.LocalOrganizationId).ToString("D");
        var workspace = Guid.NewGuid().ToString("D");
        var repository = Guid.NewGuid().ToString("D");
        await using var db = EpicDbContextFactory.Create(database);
        db.Add(new WorkspaceRow(workspace, organization, "workspace", "Workspace"));
        db.Add(new RepositoryRow { RepositoryId = repository, OrganizationId = organization, Origin = "Local", ShortName = "repo" });
        db.Add(new WorkspaceRepositoryRow(repository, workspace, organization, "Repository", "REPOSITORY", "C:/repo"));
        await db.SaveChangesAsync();
        return repository;
    }

    private sealed class Origin : ICheckoutOriginReader
    {
        public Task<string> ReadAsync(string? checkoutPath, CancellationToken cancellationToken) =>
            Task.FromResult("https://dev.azure.com/example/Project/_git/Repository");
    }

    private sealed class Source : IRepositoryPullRequestSource
    {
        internal bool Fail { get; set; }
        public Task<IReadOnlyList<PullRequest>> ListAsync(string origin, CancellationToken cancellationToken) =>
            Fail ? throw new PullRequestAccessException("Provider unavailable.") : Task.FromResult<IReadOnlyList<PullRequest>>([Pull(42), Pull(7)]);
        public Task<(PullRequest Observation, PullRequestEvidence Evidence)> ReadDetailAsync(string origin, int number, CancellationToken cancellationToken) =>
            throw new NotSupportedException();
        public Task<PullRequest> ReadAsync(string origin, int number, CancellationToken cancellationToken) =>
            Fail ? throw new PullRequestAccessException("Provider unavailable.") : Task.FromResult(Pull(number));
        internal static PullRequest Pull(int number) => new(new("ado", "https://dev.azure.com/example", "native-repository"), number, null, null,
            "refs/heads/fix", "refs/heads/main", "Fix " + number, "Active", false, "Author", null, null, null, DateTimeOffset.UtcNow);
    }
}
