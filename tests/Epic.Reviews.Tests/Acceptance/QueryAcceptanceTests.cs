using Epic.Reviews.Contracts;
using Epic.Reviews.Contracts.Findings;
using Epic.Reviews.Data.Sql;
using Epic.Reviews.Domain.Base;
using Epic.Reviews.Findings;
using Epic.Testing;
using Microsoft.EntityFrameworkCore;
using Xunit;
using DomainFinding = Epic.Reviews.Domain.Finding;

namespace Epic.Reviews.Tests.Acceptance;

public sealed class QueryAcceptanceTests
{
    /// <summary>
    /// Distinguishes Unicode/case trimming and literal wildcard characters from plain and absent search terms.
    /// </summary>
    /// <value>Rows contain the input term and the independently expected registration operation-key sequence.</value>
    public static TheoryData<string, string[]> SearchCases => new()
    {
        { "  éChEc  ", ["accent"] },
        { "%", ["accent"] },
        { "_", ["accent"] },
        { "echec", ["plain"] },
        { "absent", [] }
    };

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
    [Theory]
    [MemberData(nameof(SearchCases))]
    [EpicRequirement("BR-REVIEW-READS")]
    public async Task QueryAsync_LiteralSearch_ReturnsExactMatchingRegistrations(string term, string[] operations)
    {
        await using ReviewsScenario scenario = await ReviewsScenario.CreateAsync();
        await scenario.ExecuteAsync<IFindingService, Reviews.Contracts.Findings.FindingResponse>((service, token) =>
            service.RegisterAsync(new("accent", "ÉCHEC 100% queue", "Literal_name", "owner", "REPO", "r-accent", 1, "High", "",
                ReviewsScenario.Repository), token).AsTask());
        await scenario.ExecuteAsync<IFindingService, Reviews.Contracts.Findings.FindingResponse>((service, token) =>
            service.RegisterAsync(new("plain", "Echec 1000 queue", "Different description", "owner", "REPO", "r-plain", 1, "Low", "",
                ReviewsScenario.Repository), token).AsTask());

        IReadOnlyList<Reviews.Contracts.Findings.FindingResponse> results = await scenario.ExecuteAsync<IFindingService, IReadOnlyList<Reviews.Contracts.Findings.FindingResponse>>(
            (service, token) => service.QueryAsync(term, token).AsTask());

        Assert.Equal(operations, results.Select(item => item.OperationKey));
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
    [Fact]
    [EpicRequirement("BR-REVIEW-READS")]
    public async Task QueryAsync_EqualCreationTimes_ReturnsFirst100Identities()
    {
        // Each arranged Finding commits separately; this case measures ordering rather than disk throughput.
        await using ReviewsScenario scenario = await ReviewsScenario.CreateAsync(timeout: TimeSpan.FromMinutes(2));
        ConcernContentRevision revision = FindingRequestMapper.Admit(new RegisterFindingRequest("seed", "Bounded queue", "Description", "owner", "REPO", "bounded", 1, "Low", "",
            ReviewsScenario.Repository)).Revision;
        await scenario.ExecuteAsync<IFindingStorageService, bool>(async (storage, token) =>
        {
            foreach (int index in Enumerable.Range(0, 102).Reverse())
            {
                await ReviewTestData.RetainFindingAsync(storage, DomainFinding.CreateDirect(new($"ordered-{index:D3}"), new("owner"),
                    revision, ReviewsScenario.DecidedAt), ReviewsScenario.Repository, $"ordered-{index:D3}", token);
            }
            return true;
        });

        IReadOnlyList<Reviews.Contracts.Findings.FindingResponse> results = await scenario.ExecuteAsync<IFindingService, IReadOnlyList<Reviews.Contracts.Findings.FindingResponse>>(
            (service, token) => service.QueryAsync("", token).AsTask());

        Assert.Equal(100, results.Count);
        Assert.Equal(Enumerable.Range(0, 100).Select(index => $"ordered-{index:D3}"), results.Select(item => item.Id));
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
    [Fact]
    [EpicRequirement("BR-REVIEW-READS")]
    public async Task ReadAsync_FirstPage_ReturnsLatestTwoCollections()
    {
        await using ReviewsScenario scenario = await ArrangePagesAsync();

        ReviewSnapshot page = await scenario.SnapshotAsync(size: 2);

        Assert.Equal(new[] { "third", "second" }, page.Flags.Items.Select(item => item.Id));
        Assert.Equal(new[] { "third", "second" }, page.Findings.Items.Select(item => item.SourceFlagId));
        Assert.Equal(2L, page.Flags.NextCursor);
        Assert.Equal(2L, page.Findings.NextCursor);
    }

    /// <summary>
    /// Separates continuing Findings, Flags or both so advancing one collection cannot hide advancement of the other.
    /// </summary>
    /// <value>Rows contain the two cursor-selection flags and expected ordered Finding-origin and Flag-identity arrays.</value>
    public static TheoryData<bool, bool, string[], string[]> Continuations => new()
    {
        { true, true, ["first"], ["first"] },
        { true, false, ["first"], ["third", "second"] },
        { false, true, ["third", "second"], ["first"] }
    };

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
    [Theory]
    [MemberData(nameof(Continuations))]
    [EpicRequirement("BR-REVIEW-READS")]
    public async Task ReadAsync_Continuation_UsesIndependentExclusiveCursors(bool continueFindings, bool continueFlags, string[] findings, string[] flags)
    {
        await using ReviewsScenario scenario = await ArrangePagesAsync();
        ReviewSnapshot initial = await scenario.SnapshotAsync(size: 2);

        ReviewSnapshot page = await scenario.SnapshotAsync(size: 2,
            findingCursor: continueFindings ? initial.Findings.NextCursor : null,
            flagCursor: continueFlags ? initial.Flags.NextCursor : null);

        Assert.Equal(findings, page.Findings.Items.Select(item => item.SourceFlagId));
        Assert.Equal(flags, page.Flags.Items.Select(item => item.Id));
        Assert.Equal(continueFindings ? null : 2L, page.Findings.NextCursor);
        Assert.Equal(continueFlags ? null : 2L, page.Flags.NextCursor);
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
    [Theory]
    [InlineData(0, null, null)]
    [InlineData(101, null, null)]
    [InlineData(50, -1L, null)]
    [InlineData(50, null, -1L)]
    [EpicRequirement("BR-REVIEW-READS")]
    public async Task ReadAsync_InvalidBounds_RejectsQuery(int size, long? findingCursor, long? flagCursor)
    {
        await using ReviewsScenario scenario = await ReviewsScenario.CreateAsync();

        ReviewValidationException error = await Assert.ThrowsAsync<ReviewValidationException>(() =>
            scenario.SnapshotAsync(size: size, findingCursor: findingCursor, flagCursor: flagCursor));

        Assert.Contains(size is < 1 or > 100 ? "Page size" : "Continuation", error.Message, StringComparison.Ordinal);
    }

    private static async Task<ReviewsScenario> ArrangePagesAsync()
    {
        ReviewsScenario scenario = await ReviewsScenario.CreateAsync();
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
