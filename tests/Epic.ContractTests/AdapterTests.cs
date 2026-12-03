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

namespace Epic.ContractTests;

[Property("Boundary", "Contract")]
public sealed class AdapterTests : IDisposable
{
    private readonly TemporaryDirectory _directory = new();
    private FindingService Sut => ReviewAdapters.FindingService(new TestContextFactory(Path.Combine(_directory.Path, "reviews.db")));

    public void Dispose() => _directory.Dispose();

    [Test, Property("Requirement", "finding-storage")]
    public async Task RegisterAsync_CommittedOperationAfterReopen_ReconcilesOriginalFinding()
    {
        // Arrange
        var path = Path.Combine(_directory.Path, "reviews.db");
        var request = new RegisterFindingRequest("operation-29", "Title 31", "Description 43", "owner-17", "repo-19", "revision-23", 1, "High", "YQ0K", FixtureIds.Repository);
        FindingResponse committed;
        FindingService initial = ReviewAdapters.FindingService(new TestContextFactory(path));
        await Epic.Testing.TestDatabase.CreateAsync(path);

        await CatalogSeed.EnsureRepositoryAsync(path, FixtureIds.Repository);
        committed = await initial.RegisterAsync(request, CancellationToken.None);
        FindingService subject = ReviewAdapters.FindingService(new TestContextFactory(path));

        // Act
        FindingResponse result = await subject.RegisterAsync(request, CancellationToken.None);

        // Assert
        await Assert.That(result).IsEqualTo(committed);
        await Assert.That(result.OperationKey).IsEqualTo("operation-29");
        await Assert.That(result.Title).IsEqualTo("Title 31");
        await Assert.That(result.Description).IsEqualTo("Description 43");
    }

    [Test, Property("Requirement", "finding-storage")]
    public async Task RegisterAsync_ReusedKeyWithDifferentPayload_RejectsConflict()
    {
        // Arrange
        FindingService subject = Sut;
        await Epic.Testing.TestDatabase.CreateAsync(Path.Combine(_directory.Path, "reviews.db"));

        await CatalogSeed.EnsureRepositoryAsync(Path.Combine(_directory.Path, "reviews.db"), FixtureIds.Repository);
        await subject.RegisterAsync(new("operation-29", "Title 31", "Description 43", "owner-17", "repo-19", "revision-23", 1, "High", "YQ0K", FixtureIds.Repository), CancellationToken.None);

        // Act
        Func<Task> act = () =>
            subject.RegisterAsync(new("operation-29", "Different title 47", "Different description 53", "owner-17", "repo-19", "revision-23", 1, "High", "", FixtureIds.Repository), CancellationToken.None).AsTask();

        // Assert
        ReviewConflictException error = (await Assert.That(act).ThrowsExactly<ReviewConflictException>())!;

        await Assert.That(error.Message).Contains("Operation key", StringComparison.Ordinal);
    }

    [Test, Property("Requirement", "finding-storage")]
    public async Task GetAsync_StoredFinding_MapsAllFieldsWithoutSwapping()
    {
        // Arrange
        FindingService subject = Sut;
        await Epic.Testing.TestDatabase.CreateAsync(Path.Combine(_directory.Path, "reviews.db"));

        await CatalogSeed.EnsureRepositoryAsync(Path.Combine(_directory.Path, "reviews.db"), FixtureIds.Repository);
        FindingResponse expected = await subject.RegisterAsync(new("operation-29", "Title 31", "Description 43", "owner-17", "repo-19", "revision-23", 1, "High", "YQ0K", FixtureIds.Repository), CancellationToken.None);

        // Act
        FindingResponse? result = await subject.GetAsync(expected.Id, CancellationToken.None);

        // Assert
        await Assert.That(result?.Detail).IsNotNull();
        await Assert.That(result! with { Detail = null }).IsEqualTo(expected);
        await Assert.That(result!.Detail!.OwnerReference).IsEqualTo("owner-17");
        await Assert.That(result.Detail.Origin).IsEqualTo("direct");
        await Assert.That(result.Detail.SourceFlagId).IsNull();
        await Assert.That(result.Detail.InitialRevision.RepositoryKey).IsEqualTo("repo-19");
        await Assert.That(result.Detail.InitialRevision.RevisionId).IsEqualTo("revision-23");
        await Assert.That(result.Detail.InitialRevision.ReportBytes).IsEquivalentTo(new byte[] { 97, 13, 10 }, CollectionOrdering.Matching);
        await Assert.That(result.Detail.CurrentRevision.Digest).IsEqualTo(result.Detail.InitialRevision.Digest);
    }

    [Test, Property("Requirement", "finding-storage")]
    public async Task QueryAsync_MatchingDescription_ReturnsOnlyMatchingFinding()
    {
        // Arrange
        FindingService subject = Sut;
        await Epic.Testing.TestDatabase.CreateAsync(Path.Combine(_directory.Path, "reviews.db"));

        await CatalogSeed.EnsureRepositoryAsync(Path.Combine(_directory.Path, "reviews.db"), FixtureIds.Repository);
        FindingResponse expected = await subject.RegisterAsync(new("key-17", "Title 29", "Needle 31", "owner-17", "repo-19", "revision-23", 1, "High", "", FixtureIds.Repository), CancellationToken.None);
        await subject.RegisterAsync(new("key-43", "Different 47", "Excluded 53", "owner-17", "repo-19", "revision-24", 1, "High", "", FixtureIds.Repository), CancellationToken.None);

        // Act
        IReadOnlyList<FindingResponse> result = await subject.QueryAsync(" needle ", CancellationToken.None);

        // Assert
        await Assert.That(result.Single()).IsEqualTo(expected);
    }

    [Test, Property("Requirement", "finding-storage")]
    public async Task RegisterAsync_ConcurrentSameOperation_CommitsOneIdentity()
    {
        // Arrange
        FindingService subject = Sut;
        await Epic.Testing.TestDatabase.CreateAsync(Path.Combine(_directory.Path, "reviews.db"));

        await CatalogSeed.EnsureRepositoryAsync(Path.Combine(_directory.Path, "reviews.db"), FixtureIds.Repository);
        var request = new RegisterFindingRequest("operation-29", "Title 31", "Description 43", "owner-17", "repo-19", "revision-23", 1, "High", "YQ0K", FixtureIds.Repository);

        // Act
        FindingResponse[] results = await Task.WhenAll(Enumerable.Range(0, 100).Select(_ => subject.RegisterAsync(request, CancellationToken.None).AsTask()));

        // Assert
        await Assert.That(results.Length).IsEqualTo(100);
        await Assert.That(results.Select(result => result.Id).Distinct(StringComparer.Ordinal)).HasSingleItem();
        foreach (FindingResponse result in results)
        {
            await Assert.That(result.OperationKey).IsEqualTo(request.OperationKey);
        }
    }

    private sealed class TestContextFactory(string path) : IDbContextFactory<ReviewsDbContext>
    {
        public ReviewsDbContext CreateDbContext() => ReviewsDbContext.Create(path);
    }

    [Test, Property("Requirement", "finding-storage")]
    public async Task QueryAsync_InaccessibleStore_ReturnsSafeClassifiedFailure()
    {
        // Arrange
        var path = Path.Combine(_directory.Path, "reviews.db");
        FindingService subject = ReviewAdapters.FindingService(new TestContextFactory(path));
        // A directory cannot be opened as a SQLite database on Windows or Linux.
        Directory.CreateDirectory(path);

        // Act
        Func<Task> act = () => subject.QueryAsync(null, CancellationToken.None).AsTask();

        // Assert
        ReviewStorageException error = (await Assert.That(act).ThrowsExactly<ReviewStorageException>())!;

        await Assert.That(error.InnerException).IsTypeOf<Microsoft.Data.Sqlite.SqliteException>();
        await Assert.That(error.Failure).IsEqualTo(ReviewStorageFailure.Unavailable);
        await Assert.That(error.Message).DoesNotContain(path, StringComparison.Ordinal);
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
