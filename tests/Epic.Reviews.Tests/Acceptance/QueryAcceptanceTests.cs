using Epic.Reviews.Contracts;
using Epic.Reviews.Contracts.Findings;
using Epic.Reviews.Data.Sql;
using Epic.Reviews.Domain.Base;
using Epic.Reviews.Findings;
using Epic.Testing;
using Microsoft.EntityFrameworkCore;
using DomainFinding = Epic.Reviews.Domain.Finding;

namespace Epic.Reviews.Tests.Acceptance;

public sealed class QueryAcceptanceTests
{
    private static Task<ReviewsScenario> Sut => ReviewsScenario.CreateAsync();

    /// <summary>
    /// Distinguishes Unicode/case trimming and literal wildcard characters from plain and absent search terms.
    /// </summary>
    /// <value>Rows contain the input term and the independently expected registration operation-key sequence.</value>
    public static IEnumerable<Func<(string, string[])>> SearchCases() =>
    [
        () => ("  éChEc  ", ["accent"]),
        () => ("%", ["accent"]),
        () => ("_", ["accent"]),
        () => ("echec", ["plain"]),
        () => ("absent", [])
    ];

    /// <summary>
    /// Search must trim input and use literal ordinal case-insensitive matching across title and description.
    /// </summary>
    /// <param name="term">A Unicode term, SQL wildcard character or absent term.</param>
    /// <param name="operations">The independent expected registration identities in result order.</param>
    /// <remarks>
    /// <para>Given two registered Findings with accented/plain titles and an underscore in one description, the
    /// rows exercise trimmed mixed-case Unicode, literal percent, literal underscore, plain echec and a missing
    /// term.</para>
    /// <para>The returned operation-key sequence must equal the independent expected collection, including empty
    /// results for the missing term. This is the FindingService search contract; workspace-scoped overview/detail
    /// visibility is covered separately.</para>
    /// </remarks>
    [Test]
    [MethodDataSource(nameof(SearchCases))]
    [EpicRequirement("BR-REVIEW-READS")]
    public async Task QueryAsync_LiteralSearch_ReturnsExactMatchingRegistrations(string term, string[] operations)
    {
        // Arrange
        await using ReviewsScenario scenario = await Sut;
        await scenario.ExecuteAsync<IFindingService, Reviews.Contracts.Findings.FindingResponse>((service, token) =>
            service.RegisterAsync(new("accent", "ÉCHEC 100% queue", "Literal_name", "owner", "REPO", "r-accent", 1, "High", "",
                ReviewsScenario.Repository), token).AsTask());
        await scenario.ExecuteAsync<IFindingService, Reviews.Contracts.Findings.FindingResponse>((service, token) =>
            service.RegisterAsync(new("plain", "Echec 1000 queue", "Different description", "owner", "REPO", "r-plain", 1, "Low", "",
                ReviewsScenario.Repository), token).AsTask());

        // Act
        IReadOnlyList<Reviews.Contracts.Findings.FindingResponse> results = await scenario.ExecuteAsync<IFindingService, IReadOnlyList<Reviews.Contracts.Findings.FindingResponse>>(
            (service, token) => service.QueryAsync(term, token).AsTask());

        // Assert
        await Assert.That(results.Select(item => item.OperationKey!)).IsEquivalentTo(operations, CollectionOrdering.Matching);
    }

    /// <summary>
    /// Equal creation times must use stable identity ordering and enforce the 100-result bound.
    /// </summary>
    /// <remarks>
    /// <para>Given 102 directly persisted Findings with one fixed creation time and reverse identity insertion
    /// order, query the application with an empty search term.</para>
    /// <para>The result must contain exactly ordered-000 through ordered-099. This isolates the 100-item cap and
    /// identity tie-break from wall time, insertion order and randomly generated registration identities.</para>
    /// </remarks>
    [Test]
    [EpicRequirement("BR-REVIEW-READS")]
    public async Task QueryAsync_EqualCreationTimes_ReturnsFirst100Identities()
    {
        // Arrange
        await using ReviewsScenario scenario = await Sut;
        ConcernContentRevision revision = FindingRequestMapper.Admit(new RegisterFindingRequest("seed", "Bounded queue", "Description", "owner", "REPO", "bounded", 1, "Low", "",
            ReviewsScenario.Repository)).Revision;
        await scenario.ExecuteAsync<IFindingStorageService, bool>(async (storage, token) =>
        {
            await ReviewTestData.RetainFindingAsync(storage, DomainFinding.CreateDirect(new("ordered-101"), new("owner"), revision,
                ReviewsScenario.DecidedAt), ReviewsScenario.Repository, "seed", token);
            return true;
        });
        await using ReviewsDbContext db = scenario.OpenContext();
        await db.Database.ExecuteSqlRawAsync("""
            WITH RECURSIVE remaining(n) AS (VALUES(100) UNION ALL SELECT n - 1 FROM remaining WHERE n > 0)
            INSERT INTO Findings (FindingId, OwnerReference, SourceFlagId, RepositoryId, InitialRevisionId, CurrentRevisionId, CreatedUtc, UpdatedUtc, Version)
            SELECT printf('ordered-%03d', n), OwnerReference, SourceFlagId, RepositoryId, InitialRevisionId, CurrentRevisionId, CreatedUtc, UpdatedUtc, Version
            FROM remaining CROSS JOIN Findings WHERE FindingId = 'ordered-101'
            """, scenario.Token);

        // Act
        IReadOnlyList<Reviews.Contracts.Findings.FindingResponse> results = await scenario.ExecuteAsync<IFindingService, IReadOnlyList<Reviews.Contracts.Findings.FindingResponse>>(
            (service, token) => service.QueryAsync("", token).AsTask());

        // Assert
        await Assert.That(results.Count).IsEqualTo(100);
        await Assert.That(results.Select(item => item.Id)).IsEquivalentTo(Enumerable.Range(0, 100).Select(index => $"ordered-{index:D3}"), CollectionOrdering.Matching);
    }

    /// <summary>
    /// The initial overview must return the latest bounded entries with independent continuation cursors.
    /// </summary>
    /// <remarks>
    /// <para>Given first, second and third Flags were raised and accepted in that order in an isolated store,
    /// request two items per overview collection.</para>
    /// <para>Both pages must identify third then second and expose the independent continuation number 2. This pins
    /// the initial page's descending display order; continuation behavior belongs to
    /// <see cref="ReadAsync_Continuation_UsesIndependentExclusiveCursors"/>.</para>
    /// </remarks>
    [Test]
    [EpicRequirement("BR-REVIEW-READS")]
    public async Task ReadAsync_FirstPage_ReturnsLatestTwoCollections()
    {
        // Arrange
        await using ReviewsScenario scenario = await ArrangePagesAsync();

        // Act
        ReviewSnapshot page = await scenario.SnapshotAsync(size: 2);

        // Assert
        await Assert.That(page.Flags.Items.Select(item => item.Id)).IsEquivalentTo(new[] { "third", "second" }, CollectionOrdering.Matching);
        await Assert.That(page.Findings.Items.Select(item => item.SourceFlagId!)).IsEquivalentTo(new[] { "third", "second" }, CollectionOrdering.Matching);
        await Assert.That(page.Flags.NextCursor).IsEqualTo(2L);
        await Assert.That(page.Findings.NextCursor).IsEqualTo(2L);
    }

    /// <summary>
    /// Separates continuing Findings, Flags or both so advancing one collection cannot hide advancement of the other.
    /// </summary>
    /// <value>Rows contain the two cursor-selection flags and expected ordered Finding-origin and Flag-identity arrays.</value>
    public static IEnumerable<Func<(bool, bool, string[], string[])>> Continuations() =>
    [
        () => (true, true, ["first"], ["first"]),
        () => (true, false, ["first"], ["third", "second"]),
        () => (false, true, ["third", "second"], ["first"])
    ];

    /// <summary>
    /// Continuing one collection must not advance the other; supplied cursors are exclusive.
    /// </summary>
    /// <param name="continueFindings">Whether to supply the first Finding cursor.</param>
    /// <param name="continueFlags">Whether to supply the first Flag cursor.</param>
    /// <param name="findings">The expected Finding origin identities in order.</param>
    /// <param name="flags">The expected Flag identities in order.</param>
    /// <remarks>
    /// <para>Given the first two-item overview page, supply its Finding cursor, its Flag cursor, or both, as
    /// selected by the theory row.</para>
    /// <para>Only the continued collection may advance to first and become exhausted; an uncontinued collection
    /// must still return third/second with cursor 2. The expected arrays and cursor states are checked for every
    /// row.</para>
    /// </remarks>
    [Test]
    [MethodDataSource(nameof(Continuations))]
    [EpicRequirement("BR-REVIEW-READS")]
    public async Task ReadAsync_Continuation_UsesIndependentExclusiveCursors(bool continueFindings, bool continueFlags, string[] findings, string[] flags)
    {
        // Arrange
        await using ReviewsScenario scenario = await ArrangePagesAsync();
        ReviewSnapshot initial = await scenario.SnapshotAsync(size: 2);

        // Act
        ReviewSnapshot page = await scenario.SnapshotAsync(size: 2,
            findingCursor: continueFindings ? initial.Findings.NextCursor : null,
            flagCursor: continueFlags ? initial.Flags.NextCursor : null);

        // Assert
        await Assert.That(page.Findings.Items.Select(item => item.SourceFlagId!)).IsEquivalentTo(findings, CollectionOrdering.Matching);
        await Assert.That(page.Flags.Items.Select(item => item.Id)).IsEquivalentTo(flags, CollectionOrdering.Matching);
        await Assert.That(page.Findings.NextCursor).IsEqualTo(continueFindings ? null : 2L);
        await Assert.That(page.Flags.NextCursor).IsEqualTo(continueFlags ? null : 2L);
    }

    /// <summary>
    /// Out-of-range page sizes and negative cursors must fail as caller errors.
    /// </summary>
    /// <param name="size">The requested per-collection count; only 1 through 100 is supported.</param>
    /// <param name="findingCursor">An optional exclusive display-number bound.</param>
    /// <param name="flagCursor">An independent optional exclusive display-number bound.</param>
    /// <remarks>
    /// <para>Each row changes one bound: page size 0, page size 101, Finding cursor -1, or Flag cursor -1. Other
    /// bounds remain valid.</para>
    /// <para>The public query must throw <c>ArgumentOutOfRangeException</c> naming query. The case covers these
    /// boundary violations, not every numeric value or a malformed workspace identity.</para>
    /// </remarks>
    [Test]
    [Arguments(0, null, null)]
    [Arguments(101, null, null)]
    [Arguments(50, -1L, null)]
    [Arguments(50, null, -1L)]
    [EpicRequirement("BR-REVIEW-READS")]
    public async Task ReadAsync_InvalidBounds_RejectsQuery(int size, long? findingCursor, long? flagCursor)
    {
        // Arrange
        await using ReviewsScenario scenario = await Sut;

        // Act
        Func<Task> act = () =>
            scenario.SnapshotAsync(size: size, findingCursor: findingCursor, flagCursor: flagCursor);

        // Assert
        ReviewValidationException error = (await Assert.That(act).ThrowsExactly<ReviewValidationException>())!;

        await Assert.That(error.Message).Contains(size is < 1 or > 100 ? "Page size" : "Continuation", StringComparison.Ordinal);
    }

    private static async Task<ReviewsScenario> ArrangePagesAsync()
    {
        ReviewsScenario scenario = await Sut;
        try
        {
            foreach (string id in new[] { "first", "second", "third" })
            {
                await scenario.RaiseAsync(id);
                await scenario.DecideAsync(id, FlagVerdict.Accepted);
            }
            return scenario;
        }
        catch { await scenario.DisposeAsync(); throw; }
    }
}
