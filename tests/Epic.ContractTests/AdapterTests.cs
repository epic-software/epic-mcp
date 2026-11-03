using Epic.Labs.Findings.Persistence;
using Microsoft.EntityFrameworkCore;
using Epic.Analysis;
using Epic.Labs.Findings;
using ModelContextProtocol;
using Xunit;

namespace Epic.ContractTests;

[Trait("Boundary", "Contract")]
public sealed class AdapterTests
{
    [Fact, Trait("Requirement", "roslyn-contract")]
    public async Task AnalyzeAsync_SyntaxError_ProjectsIndependentDiagnosticFields()
    {
        var subject = new RoslynCodeAnalyzer();

        var result = await subject.AnalyzeAsync(new("class Subject17 {\n int field29 = ;\n}"), CancellationToken.None);

        var issue = Assert.Single(result);
        Assert.Equal("CS1525", issue.Code);
        Assert.Equal("Error", issue.Severity);
        Assert.Equal(2, issue.Line);
        Assert.Equal(16, issue.Column);
        Assert.Contains("Invalid expression", issue.Message, StringComparison.Ordinal);
    }

    [Theory, Trait("Requirement", "roslyn-contract")]
    [InlineData(null, typeof(ArgumentNullException))] [InlineData("", typeof(ArgumentException))] [InlineData(" ", typeof(ArgumentException))]
    public async Task AnalyzeAsync_BlankCode_RejectsNamedArgument(string? code, Type expectedType)
    {
        var subject = new RoslynCodeAnalyzer();

        var error = await Record.ExceptionAsync(() => subject.AnalyzeAsync(new(code!), CancellationToken.None).AsTask());
        Assert.Equal(expectedType, error!.GetType());

        Assert.Equal("request.Code", ((ArgumentException)error!).ParamName);
    }

    [Fact, Trait("Requirement", "roslyn-contract")]
    public async Task AnalyzeAsync_PreCancelledToken_ReportsCallerCancellation()
    {
        var subject = new RoslynCodeAnalyzer();
        using var caller = new CancellationTokenSource();
        caller.Cancel();

        var error = await Assert.ThrowsAsync<OperationCanceledException>(() => subject.AnalyzeAsync(new("class Subject17 {}"), caller.Token).AsTask());

        Assert.Equal(caller.Token, error.CancellationToken);
    }

    [Fact, Trait("Requirement", "finding-storage")]
    public async Task RegisterAsync_CommittedOperationAfterReopen_ReconcilesOriginalFinding()
    {
        using var directory = new TemporaryDirectory();
        var path = Path.Combine(directory.Path, "findings.db");
        var request = new RegisterFinding("operation-29", "Title 31", "Description 43", "owner-17", "repo-19", "revision-23", 1, "major", "YQ0K");
        Finding committed;
        var initial = new SqliteFindingRepository(new TestContextFactory(path));
        await initial.InitializeAsync(CancellationToken.None);
        committed = await new FindingService(initial).RegisterAsync(request, CancellationToken.None);
        var subject = new SqliteFindingRepository(new TestContextFactory(path));

        var result = await new FindingService(subject).RegisterAsync(request, CancellationToken.None);

        Assert.Equal(committed, result);
        Assert.Equal("operation-29", result.OperationKey);
        Assert.Equal("Title 31", result.Title);
        Assert.Equal("Description 43", result.Description);
    }

    [Fact, Trait("Requirement", "finding-storage")]
    public async Task RegisterAsync_ReusedKeyWithDifferentPayload_RejectsConflict()
    {
        using var directory = new TemporaryDirectory();
        var subject = new SqliteFindingRepository(new TestContextFactory(Path.Combine(directory.Path, "findings.db")));
        await subject.InitializeAsync(CancellationToken.None);
        await new FindingService(subject).RegisterAsync(new("operation-29", "Title 31", "Description 43", "owner-17", "repo-19", "revision-23", 1, "major", "YQ0K"), CancellationToken.None);

        var error = await Assert.ThrowsAsync<ArgumentException>(() =>
            new FindingService(subject).RegisterAsync(new("operation-29", "Different title 47", "Different description 53", "owner-17", "repo-19", "revision-23", 1, "major", ""), CancellationToken.None).AsTask());

        Assert.Contains("Operation key", error.Message, StringComparison.Ordinal);
    }

    [Fact, Trait("Requirement", "finding-storage")]
    public async Task GetAsync_StoredFinding_MapsAllFieldsWithoutSwapping()
    {
        using var directory = new TemporaryDirectory();
        var subject = new SqliteFindingRepository(new TestContextFactory(Path.Combine(directory.Path, "findings.db")));
        await subject.InitializeAsync(CancellationToken.None);
        var expected = await new FindingService(subject).RegisterAsync(new("operation-29", "Title 31", "Description 43", "owner-17", "repo-19", "revision-23", 1, "major", "YQ0K"), CancellationToken.None);

        var result = await subject.GetAsync(expected.Id, CancellationToken.None);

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
        var subject = new SqliteFindingRepository(new TestContextFactory(Path.Combine(directory.Path, "findings.db")));
        await subject.InitializeAsync(CancellationToken.None);
        var expected = await new FindingService(subject).RegisterAsync(new("key-17", "Title 29", "Needle 31", "owner-17", "repo-19", "revision-23", 1, "major", ""), CancellationToken.None);
        await new FindingService(subject).RegisterAsync(new("key-43", "Different 47", "Excluded 53", "owner-17", "repo-19", "revision-24", 1, "major", ""), CancellationToken.None);

        var result = await subject.QueryAsync(" needle ", CancellationToken.None);

        Assert.Equal(expected, Assert.Single(result));
    }

    [Fact, Trait("Requirement", "finding-storage")]
    public async Task RegisterAsync_ConcurrentSameOperation_CommitsOneIdentity()
    {
        using var directory = new TemporaryDirectory();
        var subject = new SqliteFindingRepository(new TestContextFactory(Path.Combine(directory.Path, "findings.db")));
        await subject.InitializeAsync(CancellationToken.None);
        var request = new RegisterFinding("operation-29", "Title 31", "Description 43", "owner-17", "repo-19", "revision-23", 1, "major", "YQ0K");

        var results = await Task.WhenAll(Enumerable.Range(0, 100).Select(_ => new FindingService(subject).RegisterAsync(request, CancellationToken.None).AsTask()));

        Assert.Equal(100, results.Length);
        Assert.Single(results.Select(result => result.Id).Distinct(StringComparer.Ordinal));
        Assert.All(results, result => Assert.Equal(request.OperationKey, result.OperationKey));
    }

    private sealed class TestContextFactory(string path) : IDbContextFactory<FindingsDbContext>
    {
        public FindingsDbContext CreateDbContext() => new(new DbContextOptionsBuilder<FindingsDbContext>()
            .UseSqlite(FindingsDatabase.ConnectionString(path)).Options);
    }

    [Fact, Trait("Requirement", "finding-storage")]
    public async Task QueryAsync_InaccessibleStore_ReturnsSafeClassifiedFailure()
    {
        using var directory = new TemporaryDirectory();
        var path = Path.Combine(directory.Path, "findings.db");
        var subject = new SqliteFindingRepository(new TestContextFactory(path));
        await subject.InitializeAsync(CancellationToken.None);
        using var locked = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);

        var error = await Assert.ThrowsAsync<McpException>(() => subject.QueryAsync(null, CancellationToken.None).AsTask());

        Assert.IsType<Microsoft.Data.Sqlite.SqliteException>(error.InnerException);
        Assert.StartsWith("MOD101:", error.Message, StringComparison.Ordinal);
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
    public void Dispose() => Directory.Delete(Path, recursive: true);
}
