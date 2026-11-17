using Epic.Database.Migrations;
using Epic.Infra.Sqlite;
using Epic.Reviews;
using Epic.Reviews.Contracts;
using Epic.Reviews.Contracts.Findings;
using Epic.Reviews.Data.Sql;
using Epic.Reviews.Findings;
using Epic.Testing;
using Microsoft.EntityFrameworkCore;
using ModelContextProtocol;
using Xunit;

namespace Epic.ContractTests;

[Trait("Boundary", "Contract")]
public sealed class AdapterTests
{
    [Fact, Trait("Requirement", "finding-storage")]
    public async Task RegisterAsync_CommittedOperationAfterReopen_ReconcilesOriginalFinding()
    {
        using var directory = new TemporaryDirectory();
        var path = Path.Combine(directory.Path, "reviews.db");
        var request = new RegisterFindingRequest("operation-29", "Title 31", "Description 43", "owner-17", "repo-19", "revision-23", 1, "High", "YQ0K", FixtureIds.Repository);
        FindingResponse committed;
        FindingService initial = ReviewAdapters.FindingService(new TestContextFactory(path));
        await EpicDatabaseMigrator.ApplyAsync(path);

        await CatalogSeed.EnsureRepositoryAsync(path, FixtureIds.Repository);
        committed = await initial.RegisterAsync(request, CancellationToken.None);
        FindingService subject = ReviewAdapters.FindingService(new TestContextFactory(path));

        FindingResponse result = await subject.RegisterAsync(request, CancellationToken.None);

        Assert.Equal(committed, result);
        Assert.Equal("operation-29", result.OperationKey);
        Assert.Equal("Title 31", result.Title);
        Assert.Equal("Description 43", result.Description);
    }

    [Fact, Trait("Requirement", "finding-storage")]
    public async Task RegisterAsync_ReusedKeyWithDifferentPayload_RejectsConflict()
    {
        using var directory = new TemporaryDirectory();
        FindingService subject = ReviewAdapters.FindingService(new TestContextFactory(Path.Combine(directory.Path, "reviews.db")));
        await EpicDatabaseMigrator.ApplyAsync(Path.Combine(directory.Path, "reviews.db"));

        await CatalogSeed.EnsureRepositoryAsync(Path.Combine(directory.Path, "reviews.db"), FixtureIds.Repository);
        await subject.RegisterAsync(new("operation-29", "Title 31", "Description 43", "owner-17", "repo-19", "revision-23", 1, "High", "YQ0K", FixtureIds.Repository), CancellationToken.None);

        ReviewConflictException error = await Assert.ThrowsAsync<ReviewConflictException>(() =>
            subject.RegisterAsync(new("operation-29", "Different title 47", "Different description 53", "owner-17", "repo-19", "revision-23", 1, "High", "", FixtureIds.Repository), CancellationToken.None).AsTask());

        Assert.Contains("Operation key", error.Message, StringComparison.Ordinal);
    }

    [Fact, Trait("Requirement", "finding-storage")]
    public async Task GetAsync_StoredFinding_MapsAllFieldsWithoutSwapping()
    {
        using var directory = new TemporaryDirectory();
        FindingService subject = ReviewAdapters.FindingService(new TestContextFactory(Path.Combine(directory.Path, "reviews.db")));
        await EpicDatabaseMigrator.ApplyAsync(Path.Combine(directory.Path, "reviews.db"));

        await CatalogSeed.EnsureRepositoryAsync(Path.Combine(directory.Path, "reviews.db"), FixtureIds.Repository);
        FindingResponse expected = await subject.RegisterAsync(new("operation-29", "Title 31", "Description 43", "owner-17", "repo-19", "revision-23", 1, "High", "YQ0K", FixtureIds.Repository), CancellationToken.None);

        FindingResponse? result = await subject.GetAsync(expected.Id, CancellationToken.None);

        Assert.NotNull(result?.Detail);
        Assert.Equal(expected, result with { Detail = null });
        Assert.Equal("owner-17", result.Detail.OwnerReference);
        Assert.Equal("direct", result.Detail.Origin);
        Assert.Null(result.Detail.SourceFlagId);
        Assert.Equal("repo-19", result.Detail.InitialRevision.RepositoryKey);
        Assert.Equal("revision-23", result.Detail.InitialRevision.RevisionId);
        Assert.Equal(new byte[] { 97, 13, 10 }, result.Detail.InitialRevision.ReportBytes);
        Assert.Equal(result.Detail.InitialRevision.Digest, result.Detail.CurrentRevision.Digest);
    }

    [Fact, Trait("Requirement", "finding-storage")]
    public async Task QueryAsync_MatchingDescription_ReturnsOnlyMatchingFinding()
    {
        using var directory = new TemporaryDirectory();
        FindingService subject = ReviewAdapters.FindingService(new TestContextFactory(Path.Combine(directory.Path, "reviews.db")));
        await EpicDatabaseMigrator.ApplyAsync(Path.Combine(directory.Path, "reviews.db"));

        await CatalogSeed.EnsureRepositoryAsync(Path.Combine(directory.Path, "reviews.db"), FixtureIds.Repository);
        FindingResponse expected = await subject.RegisterAsync(new("key-17", "Title 29", "Needle 31", "owner-17", "repo-19", "revision-23", 1, "High", "", FixtureIds.Repository), CancellationToken.None);
        await subject.RegisterAsync(new("key-43", "Different 47", "Excluded 53", "owner-17", "repo-19", "revision-24", 1, "High", "", FixtureIds.Repository), CancellationToken.None);

        IReadOnlyList<FindingResponse> result = await subject.QueryAsync(" needle ", CancellationToken.None);

        Assert.Equal(expected, Assert.Single(result));
    }

    [Fact, Trait("Requirement", "finding-storage")]
    public async Task RegisterAsync_ConcurrentSameOperation_CommitsOneIdentity()
    {
        using var directory = new TemporaryDirectory();
        FindingService subject = ReviewAdapters.FindingService(new TestContextFactory(Path.Combine(directory.Path, "reviews.db")));
        await EpicDatabaseMigrator.ApplyAsync(Path.Combine(directory.Path, "reviews.db"));

        await CatalogSeed.EnsureRepositoryAsync(Path.Combine(directory.Path, "reviews.db"), FixtureIds.Repository);
        var request = new RegisterFindingRequest("operation-29", "Title 31", "Description 43", "owner-17", "repo-19", "revision-23", 1, "High", "YQ0K", FixtureIds.Repository);

        FindingResponse[] results = await Task.WhenAll(Enumerable.Range(0, 100).Select(_ => subject.RegisterAsync(request, CancellationToken.None).AsTask()));

        Assert.Equal(100, results.Length);
        Assert.Single(results.Select(result => result.Id).Distinct(StringComparer.Ordinal));
        Assert.All(results, result => Assert.Equal(request.OperationKey, result.OperationKey));
    }

    private sealed class TestContextFactory(string path) : IDbContextFactory<ReviewsDbContext>
    {
        public ReviewsDbContext CreateDbContext() => ReviewsDbContext.Create(path);
    }

    [Fact, Trait("Requirement", "finding-storage")]
    public async Task QueryAsync_InaccessibleStore_ReturnsSafeClassifiedFailure()
    {
        using var directory = new TemporaryDirectory();
        var path = Path.Combine(directory.Path, "reviews.db");
        FindingService subject = ReviewAdapters.FindingService(new TestContextFactory(path));
        // A directory cannot be opened as a SQLite database on Windows or Linux.
        Directory.CreateDirectory(path);

        ReviewStorageException error = await Assert.ThrowsAsync<ReviewStorageException>(() => subject.QueryAsync(null, CancellationToken.None).AsTask());

        Assert.IsType<Microsoft.Data.Sqlite.SqliteException>(error.InnerException);
        Assert.Equal(ReviewStorageFailure.Unavailable, error.Failure);
        Assert.DoesNotContain(path, error.Message, StringComparison.Ordinal);
    }
}

/// <summary>
/// Randomness isolates storage paths; semantic fixture identities remain fixed.
/// </summary>
internal sealed class TemporaryDirectory : IDisposable
{
    internal string Path { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "epic-contracts", Guid.NewGuid().ToString("N"));
    internal TemporaryDirectory() => Directory.CreateDirectory(Path);
    public void Dispose()
    {
        // Connections are pooled, so the provider still holds the database file. A connection that a test
        // never returned stays open and makes the delete fail, which is how a leak shows up.
        EpicDatabase.ReleasePooledConnections();
        Directory.Delete(Path, recursive: true);
    }
}

internal static class FixtureIds
{
    internal static readonly Guid Repository = new("10000000-0000-0000-0000-000000000001");
}
