using System.Globalization;
using System.Net;
using System.Text;
using Epic.Workspace.Contracts;
using Epic.Workspace.Data.Providers;

namespace Epic.ContractTests;

/// <summary>
/// Verifies the runs read of a hosted repository against in-memory provider endpoints: what is asked of GitHub, with
/// which credential, what comes back or is refused, and that Azure DevOps is refused before anything is used.
/// </summary>
public sealed class HostedRunReadTests
{
    private const string Token = "runs-fixture";
    private const string Commit = "1111111111111111111111111111111111111111";
    private const string Root = "https://api.github.com/repositories/42/actions/runs";
    private const string JobsRoot = Root + "/7/attempts/3/jobs?per_page=100&page=";
    private const string Required = "\"id\":7,\"run_attempt\":3,\"head_sha\":\"" + Commit + "\",\"repository\":{\"id\":42}";
    private const string RequiredOfJob = "\"id\":11,\"run_id\":7";

    private static readonly Guid s_workspace = Guid.Parse("20000000-0000-0000-0000-000000000002");
    private static readonly WorkspaceProviderConnection s_gitHub =
        new(Guid.Parse("30000000-0000-0000-0000-000000000003"), s_workspace, "GitHub", new("https://github.com"));
    private static readonly WorkspaceProviderConnection s_ado =
        new(Guid.Parse("40000000-0000-0000-0000-000000000004"), s_workspace, "AzureDevOps", new("https://dev.azure.com/approved"));
    private static readonly ResolvedHostedRepository s_gitHubRepository =
        new(new("github", "https://github.com/owner", "42"), "Owner/ledger", "ledger", new("https://github.com/Owner/ledger.git"));
    private static readonly ResolvedHostedRepository s_adoRepository =
        new(new("ado", "https://dev.azure.com/approved", "10000000-0000-0000-0000-000000000001"), "Finance/Ledger", "Ledger",
            new("https://dev.azure.com/approved/Finance/_git/Ledger"));

    /// <summary>
    /// Reads the page that was asked for by the repository ID, with a credential for the runs of that repository
    /// alone, and returns each fact of a run in its own place.
    /// </summary>
    [Test]
    public async Task ListRuns_ReadsThePage_AndReturnsEachFactOfARun(CancellationToken cancellationToken)
    {
        // Arrange
        var source = new RunsCredentials();
        var requests = new List<(string Address, string? Authorization)>();
        using HostedTestServices services = Services(request =>
        {
            requests.Add((request.RequestUri!.AbsoluteUri, request.Headers.Authorization?.Parameter));
            return Json($$$"""
                {"total_count":4321,"workflow_runs":[
                {"id":9007199254740993,"run_attempt":2,"run_number":815,"head_sha":"{{{Commit}}}","repository":{"id":42},
                "name":"Build","path":".github/workflows/build.yml","display_title":"Close the ledger","head_branch":"feature/close",
                "event":"push","actor":{"login":"starter"},"triggering_actor":{"login":"rerunner"},
                "status":"completed","conclusion":"failure",
                "created_at":"2026-12-29T10:00:01Z","run_started_at":"2026-12-29T11:00:02Z","updated_at":"2026-12-29T12:00:03Z"},
                {"id":7,"run_attempt":3,"head_sha":"{{{Commit}}}","repository":{"id":42}}]}
                """);
        }, source);

        // Act
        HostedRunPage page = await services.Reader.ListRunsAsync(s_gitHub, s_gitHubRepository, 3, cancellationToken);

        // Assert
        await Assert.That(page.TotalCount).IsEqualTo(4321);
        await Assert.That(page.Runs).IsEquivalentTo(new[]
        {
            new HostedRun(9007199254740993, 2, Commit)
            {
                Number = 815,
                WorkflowName = "Build",
                WorkflowPath = ".github/workflows/build.yml",
                Title = "Close the ledger",
                Branch = "feature/close",
                Event = "push",
                Actor = "rerunner",
                Status = "completed",
                Conclusion = "failure",
                CreatedAt = new DateTimeOffset(2026, 12, 29, 10, 0, 1, TimeSpan.Zero),
                StartedAt = new DateTimeOffset(2026, 12, 29, 11, 0, 2, TimeSpan.Zero),
                UpdatedAt = new DateTimeOffset(2026, 12, 29, 12, 0, 3, TimeSpan.Zero)
            },
            new HostedRun(7, 3, Commit)
        }, CollectionOrdering.Matching);
        await Assert.That(requests).IsEquivalentTo(new (string, string?)[] { (Root + "?per_page=100&page=3&exclude_pull_requests=true", Token) }, CollectionOrdering.Matching);
        await Assert.That(source.Asked()).IsEquivalentTo(new[] { (s_gitHub.Id, ProviderAccessKind.Runs, "42") }, CollectionOrdering.Matching);
    }

    /// <summary>
    /// Returns a page without runs with the count GitHub announces, as for a page after the last run.
    /// </summary>
    [Test]
    public async Task ListRuns_OfAPageWithoutRuns_ReturnsTheCount(CancellationToken cancellationToken)
    {
        // Arrange
        using HostedTestServices services = Services(_ => Json("""{"total_count":12,"workflow_runs":[]}"""));

        // Act
        HostedRunPage page = await services.Reader.ListRunsAsync(s_gitHub, s_gitHubRepository, 2, cancellationToken);

        // Assert
        await Assert.That(page.TotalCount).IsEqualTo(12);
        await Assert.That(page.Runs).IsEmpty();
    }

    /// <summary>
    /// Asks for the first and for the last page a caller may name.
    /// </summary>
    [Test]
    [Arguments(1, "?per_page=100&page=1&exclude_pull_requests=true")]
    [Arguments(100, "?per_page=100&page=100&exclude_pull_requests=true")]
    public async Task ListRuns_AtABoundOfThePages_AsksForThatPage(int page, string expected, CancellationToken cancellationToken)
    {
        // Arrange
        var requests = new List<string>();
        using HostedTestServices services = Services(request =>
        {
            requests.Add(request.RequestUri!.Query);
            return Json("""{"total_count":0,"workflow_runs":[]}""");
        });

        // Act
        await services.Reader.ListRunsAsync(s_gitHub, s_gitHubRepository, page, cancellationToken);

        // Assert
        await Assert.That(requests).IsEquivalentTo(new[] { expected }, CollectionOrdering.Matching);
    }

    /// <summary>
    /// Refuses a page outside the range before a credential is asked for and before anything is sent.
    /// </summary>
    [Test]
    [Arguments(0)]
    [Arguments(-1)]
    [Arguments(101)]
    [Arguments(int.MaxValue)]
    public async Task ListRuns_OfAPageOutsideTheRange_IsRefusedBeforeAnythingIsUsed(int page, CancellationToken cancellationToken)
    {
        // Arrange
        var source = new RunsCredentials();
        int sent = 0;
        using HostedTestServices services = Counting(() => sent++, source);

        // Act
        WorkspaceProviderException? failure = await Assert.That(() =>
            services.Reader.ListRunsAsync(s_gitHub, s_gitHubRepository, page, cancellationToken)).ThrowsExactly<WorkspaceProviderException>();

        // Assert
        await Assert.That(failure!.Failure).IsEqualTo(WorkspaceProviderFailure.InvalidRequest);
        await Assert.That(source.Asked()).IsEmpty();
        await Assert.That(sent).IsEqualTo(0);
    }

    /// <summary>
    /// Refuses an ID that names no run before a credential is asked for and before anything is sent.
    /// </summary>
    [Test]
    [Arguments(0L)]
    [Arguments(-7L)]
    public async Task ReadRun_WithAnIdThatIsNotPositive_IsRefusedBeforeAnythingIsUsed(long runId, CancellationToken cancellationToken)
    {
        // Arrange
        var source = new RunsCredentials();
        int sent = 0;
        using HostedTestServices services = Counting(() => sent++, source);

        // Act
        WorkspaceProviderException? failure = await Assert.That(() =>
            services.Reader.ReadRunAsync(s_gitHub, s_gitHubRepository, runId, cancellationToken)).ThrowsExactly<WorkspaceProviderException>();

        // Assert
        await Assert.That(failure!.Failure).IsEqualTo(WorkspaceProviderFailure.InvalidRequest);
        await Assert.That(source.Asked()).IsEmpty();
        await Assert.That(sent).IsEqualTo(0);
    }

    /// <summary>
    /// Refuses a missing repository as a mistake of the caller.
    /// </summary>
    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task RunsRead_WithoutARepository_IsAnArgumentFailure(bool list, CancellationToken cancellationToken)
    {
        // Arrange
        using HostedTestServices services = Services(_ => Json("{}"));

        // Act
        ArgumentNullException? failure = await Assert.That(() => ReadAsync(services, s_gitHub, null!, list, cancellationToken))
            .ThrowsExactly<ArgumentNullException>();

        // Assert
        await Assert.That(failure!.ParamName).IsEqualTo("repository");
    }

    /// <summary>
    /// Refuses a missing connection as a mistake of the caller.
    /// </summary>
    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task RunsRead_WithoutAConnection_IsAnArgumentFailure(bool list, CancellationToken cancellationToken)
    {
        // Arrange
        using HostedTestServices services = Services(_ => Json("{}"));

        // Act
        ArgumentNullException? failure = await Assert.That(() => ReadAsync(services, null!, s_gitHubRepository, list, cancellationToken))
            .ThrowsExactly<ArgumentNullException>();

        // Assert
        await Assert.That(failure!.ParamName).IsEqualTo("connection");
    }

    /// <summary>
    /// Refuses a repository ID in any other form than GitHub writes it before a credential is asked for and before
    /// anything is sent, so no credential is asked for one text while another repository is read. The ID is a retained
    /// one, so the failure is not one of the request.
    /// </summary>
    [Test]
    [MatrixDataSource]
    public async Task RunsRead_WithARepositoryIdThatIsNotCanonical_IsRefusedBeforeAnythingIsUsed(
        [Matrix("042", "+42", " 42", "42 ", "42\n", "-42", "0", "", "abc", "42/issues", "10000000-0000-0000-0000-000000000001", "9223372036854775808")] string id, [Matrix(true, false)] bool list,
        CancellationToken cancellationToken)
    {
        // Arrange
        var source = new RunsCredentials();
        int sent = 0;
        using HostedTestServices services = Counting(() => sent++, source);
        ResolvedHostedRepository repository = s_gitHubRepository with { Identity = new("github", "https://github.com/owner", id) };

        // Act
        WorkspaceProviderException? failure = await Assert.That(() => ReadAsync(services, s_gitHub, repository, list, cancellationToken))
            .ThrowsExactly<WorkspaceProviderException>();

        // Assert
        await Assert.That(failure!.Failure).IsEqualTo(WorkspaceProviderFailure.Unavailable);
        await Assert.That(failure.Message).IsEqualTo("The retained GitHub repository identity is invalid.");
        await Assert.That(source.Asked()).IsEmpty();
        await Assert.That(sent).IsEqualTo(0);
    }

    /// <summary>
    /// Holds the other GitHub reads by ID to the same form: a find by ID and a list of branches.
    /// </summary>
    [Test]
    [MatrixDataSource]
    public async Task GitHub_ReadByAnIdThatIsNotCanonical_IsRefusedBeforeAnythingIsUsed(
        [Matrix("042", "42 ", "42\n", "abc", "10000000-0000-0000-0000-000000000001")] string id, [Matrix(true, false)] bool find,
        CancellationToken cancellationToken)
    {
        // Arrange
        var source = new RunsCredentials();
        int sent = 0;
        using HostedTestServices services = Counting(() => sent++, source);
        ResolvedHostedRepository repository = s_gitHubRepository with { Identity = new("github", "https://github.com/owner", id) };

        // Act
        WorkspaceProviderException? failure = await Assert.That(() => find
            ? (Task)services.Reader.ResolveByIdAsync(s_gitHub, id, cancellationToken)
            : services.Reader.ListBranchesAsync(s_gitHub, repository, cancellationToken)).ThrowsExactly<WorkspaceProviderException>();

        // Assert
        await Assert.That(failure!.Failure).IsEqualTo(WorkspaceProviderFailure.Unavailable);
        await Assert.That(failure.Message).IsEqualTo("The retained GitHub repository identity is invalid.");
        await Assert.That(source.Asked()).IsEmpty();
        await Assert.That(sent).IsEqualTo(0);
    }
    /// <summary>
    /// Refuses both reads for Azure DevOps before a credential is asked for and before anything is sent.
    /// </summary>
    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task AzureDevOps_RunsRead_IsRefusedBeforeAnythingIsUsed(bool list, CancellationToken cancellationToken)
    {
        // Arrange
        var source = new RunsCredentials();
        int sent = 0;
        using HostedTestServices services = Counting(() => sent++, source);

        // Act
        WorkspaceProviderException? failure = await Assert.That(() => ReadAsync(services, s_ado, s_adoRepository, list, cancellationToken))
            .ThrowsExactly<WorkspaceProviderException>();

        // Assert
        await Assert.That(failure!.Failure).IsEqualTo(WorkspaceProviderFailure.InvalidRequest);
        await Assert.That(failure.Message).IsEqualTo("Reading automated runs is not supported for Azure DevOps.");
        await Assert.That(failure.Message).DoesNotContain("approved", StringComparison.Ordinal);
        await Assert.That(failure.Message).DoesNotContain("Ledger", StringComparison.Ordinal);
        await Assert.That(failure.Message).DoesNotContain("7", StringComparison.Ordinal);
        await Assert.That(source.Asked()).IsEmpty();
        await Assert.That(sent).IsEqualTo(0);
    }

    /// <summary>
    /// Refuses a run of another repository than the one that was asked for, on a page and on its own.
    /// </summary>
    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task Run_OfAnotherRepository_IsUnavailable(bool list, CancellationToken cancellationToken)
    {
        // Arrange
        string run = "{" + Required.Replace("\"id\":42", "\"id\":43", StringComparison.Ordinal) + "}";
        using HostedTestServices services = Services(_ => Json(list ? Page(run) : run));

        // Act
        WorkspaceProviderException? failure = await Assert.That(() => ReadAsync(services, s_gitHub, s_gitHubRepository, list, cancellationToken))
            .ThrowsExactly<WorkspaceProviderException>();

        // Assert
        await Assert.That(failure!.Failure).IsEqualTo(WorkspaceProviderFailure.Unavailable);
        await Assert.That(failure.Message).Contains("different repository", StringComparison.Ordinal);
    }

    /// <summary>
    /// Refuses a run without a usable ID, attempt, head commit or repository.
    /// </summary>
    [Test]
    [Arguments("\"id\":7,", "")]
    [Arguments("\"id\":7,", "\"id\":\"7\",")]
    [Arguments("\"id\":7,", "\"id\":0,")]
    [Arguments("\"id\":7,", "\"id\":7.5,")]
    [Arguments("\"run_attempt\":3,", "")]
    [Arguments("\"run_attempt\":3,", "\"run_attempt\":null,")]
    [Arguments("\"run_attempt\":3,", "\"run_attempt\":0,")]
    [Arguments("\"head_sha\":\"" + Commit + "\",", "")]
    [Arguments("\"head_sha\":\"" + Commit + "\",", "\"head_sha\":\"1111111\",")]
    [Arguments("\"head_sha\":\"" + Commit + "\",", "\"head_sha\":null,")]
    [Arguments(",\"repository\":{\"id\":42}", "")]
    [Arguments("\"repository\":{\"id\":42}", "\"repository\":null")]
    [Arguments("\"repository\":{\"id\":42}", "\"repository\":{}")]
    [Arguments("\"repository\":{\"id\":42}", "\"repository\":{\"id\":\"42\"}")]
    [Arguments("{" + Required + "}", "7")]
    public async Task ListRuns_WithARunThatLacksARequiredFact_IsInvalidMetadata(string member, string replacement, CancellationToken cancellationToken)
    {
        // Arrange
        string run = ("{" + Required + "}").Replace(member, replacement, StringComparison.Ordinal);
        using HostedTestServices services = Services(_ => Json(Page(run)));

        // Act
        WorkspaceProviderException? failure = await Assert.That(() =>
            services.Reader.ListRunsAsync(s_gitHub, s_gitHubRepository, 1, cancellationToken)).ThrowsExactly<WorkspaceProviderException>();

        // Assert
        await Assert.That(failure!.Failure).IsEqualTo(WorkspaceProviderFailure.InvalidMetadata);
    }

    /// <summary>
    /// Refuses a page without a usable count or without a list of runs.
    /// </summary>
    [Test]
    [Arguments("""{"workflow_runs":[]}""")]
    [Arguments("""{"total_count":"1","workflow_runs":[]}""")]
    [Arguments("""{"total_count":-1,"workflow_runs":[]}""")]
    [Arguments("""{"total_count":1.5,"workflow_runs":[]}""")]
    [Arguments("""{"total_count":1}""")]
    [Arguments("""{"total_count":1,"workflow_runs":{}}""")]
    [Arguments("[]")]
    public async Task ListRuns_WithoutACountOrAList_IsInvalidMetadata(string body, CancellationToken cancellationToken)
    {
        // Arrange
        using HostedTestServices services = Services(_ => Json(body));

        // Act
        WorkspaceProviderException? failure = await Assert.That(() =>
            services.Reader.ListRunsAsync(s_gitHub, s_gitHubRepository, 1, cancellationToken)).ThrowsExactly<WorkspaceProviderException>();

        // Assert
        await Assert.That(failure!.Failure).IsEqualTo(WorkspaceProviderFailure.InvalidMetadata);
    }

    /// <summary>
    /// Returns a full page of 100 runs.
    /// </summary>
    [Test]
    public async Task ListRuns_WithAFullPage_ReturnsEveryRun(CancellationToken cancellationToken)
    {
        // Arrange
        using HostedTestServices services = Services(_ => Json(Page(Enumerable.Range(1, 100).Select(Run).ToArray())));

        // Act
        HostedRunPage page = await services.Reader.ListRunsAsync(s_gitHub, s_gitHubRepository, 1, cancellationToken);

        // Assert
        await Assert.That(page.Runs.Select(run => run.Id)).IsEquivalentTo(Enumerable.Range(1, 100).Select(id => (long)id), CollectionOrdering.Matching);
    }

    /// <summary>
    /// Refuses a page with more runs than were asked for.
    /// </summary>
    [Test]
    public async Task ListRuns_WithMoreRunsThanAPageHolds_IsInvalidMetadata(CancellationToken cancellationToken)
    {
        // Arrange
        using HostedTestServices services = Services(_ => Json(Page(Enumerable.Range(1, 101).Select(Run).ToArray())));

        // Act
        WorkspaceProviderException? failure = await Assert.That(() =>
            services.Reader.ListRunsAsync(s_gitHub, s_gitHubRepository, 1, cancellationToken)).ThrowsExactly<WorkspaceProviderException>();

        // Assert
        await Assert.That(failure!.Failure).IsEqualTo(WorkspaceProviderFailure.InvalidMetadata);
    }

    /// <summary>
    /// Reads a page of runs above the 4 MiB cap of other metadata, up to its own cap of 16 MiB.
    /// </summary>
    [Test]
    [Arguments(4_194_305)]
    [Arguments(16_777_216)]
    public async Task ListRuns_WithAPageUpToItsCap_ReturnsIt(int size, CancellationToken cancellationToken)
    {
        // Arrange
        using HostedTestServices services = Services(_ => Json(Page("{" + Required + "}").PadRight(size)));

        // Act
        HostedRunPage page = await services.Reader.ListRunsAsync(s_gitHub, s_gitHubRepository, 1, cancellationToken);

        // Assert
        await Assert.That(page.Runs).IsEquivalentTo(new[] { new HostedRun(7, 3, Commit) }, CollectionOrdering.Matching);
    }

    /// <summary>
    /// Returns the head commit in lowercase whatever case GitHub wrote.
    /// </summary>
    [Test]
    public async Task ListRuns_WithAnUppercaseCommit_ReturnsItInLowercase(CancellationToken cancellationToken)
    {
        // Arrange
        string run = "{" + Required.Replace(Commit, "ABCDEFABCDEFABCDEFABCDEFABCDEFABCDEFABCD", StringComparison.Ordinal) + "}";
        using HostedTestServices services = Services(_ => Json(Page(run)));

        // Act
        HostedRunPage page = await services.Reader.ListRunsAsync(s_gitHub, s_gitHubRepository, 1, cancellationToken);

        // Assert
        await Assert.That(page.Runs).HasSingleItem();
        await Assert.That(page.Runs[0].Commit).IsEqualTo("abcdefabcdefabcdefabcdefabcdefabcdefabcd");
    }

    /// <summary>
    /// Names the actor of the run only when GitHub names nobody for the attempt. An unusable login of the attempt is
    /// not replaced by the login of another person.
    /// </summary>
    [Test]
    [Arguments(",\"actor\":{\"login\":\"starter\"}", "starter")]
    [Arguments(",\"actor\":{\"login\":\"starter\"},\"triggering_actor\":null", "starter")]
    [Arguments(",\"actor\":{\"login\":\"starter\"},\"triggering_actor\":{\"login\":\"a\\nb\"}", null)]
    [Arguments(",\"actor\":{\"login\":\"starter\"},\"triggering_actor\":7", null)]
    [Arguments(",\"actor\":{\"login\":\"starter\"},\"triggering_actor\":\"rerunner\"", null)]
    [Arguments(",\"actor\":{\"login\":\"starter\"},\"triggering_actor\":[{\"login\":\"rerunner\"}]", null)]
    [Arguments(",\"actor\":{\"login\":\"starter\"},\"triggering_actor\":true", null)]
    [Arguments(",\"actor\":{\"login\":\"starter\"},\"triggering_actor\":false", null)]
    [Arguments(",\"actor\":null,\"triggering_actor\":null", null)]
    [Arguments(",\"actor\":\"starter\"", null)]
    public async Task ListRuns_NamesTheActorOfTheRun_OnlyWhenTheAttemptHasNone(string members, string? expected, CancellationToken cancellationToken)
    {
        // Arrange
        using HostedTestServices services = Services(_ => Json(Page("{" + Required + members + "}")));

        // Act
        HostedRunPage page = await services.Reader.ListRunsAsync(s_gitHub, s_gitHubRepository, 1, cancellationToken);

        // Assert
        await Assert.That(page.Runs).HasSingleItem();
        await Assert.That(page.Runs[0].Actor).IsEqualTo(expected);
    }

    /// <summary>
    /// Leaves out a fact a caller can do without when GitHub states it in a form that is not usable. The value is
    /// written as it stands in the JSON of GitHub.
    /// </summary>
    [Test]
    [Arguments("name", "\"a\\u0007b\"")]
    [Arguments("path", "\"a\\nb\"")]
    [Arguments("display_title", "\"\\ud800\"")]
    [Arguments("display_title", "\"\"")]
    [Arguments("display_title", "\" \\u00a0\\u3000\"")]
    [Arguments("head_branch", "null")]
    [Arguments("head_branch", "\"a b\"")]
    [Arguments("head_branch", "\"../x\"")]
    [Arguments("event", "7")]
    [Arguments("status", "\"a\\tb\"")]
    [Arguments("conclusion", "null")]
    [Arguments("run_number", "0")]
    [Arguments("run_number", "\"815\"")]
    [Arguments("created_at", "\"yesterday\"")]
    [Arguments("created_at", "\"12/29/2026 10:00:00\"")]
    [Arguments("run_started_at", "\"2026-12-29T10:00:00\"")]
    [Arguments("run_started_at", "\"2026-12-29\"")]
    [Arguments("created_at", "\"2026-12-29T10:00:00+0200\"")]
    [Arguments("created_at", "\"20261229T100000Z\"")]
    [Arguments("created_at", "\"2026-12-29t10:00:00Z\"")]
    [Arguments("created_at", "\"2026-12-29T10:00:00z\"")]
    [Arguments("created_at", "\"2026-12-29 10:00:00Z\"")]
    [Arguments("updated_at", "\"2026-12-29T10:00:00Z\\ud800\"")]
    [Arguments("updated_at", "1798545600")]
    public async Task ListRuns_WithAnUnusableOptionalFact_ReturnsTheRunWithoutIt(string member, string value, CancellationToken cancellationToken)
    {
        // Arrange
        using HostedTestServices services = Services(_ => Json(Page("{" + Required + ",\"" + member + "\":" + value + "}")));

        // Act
        HostedRunPage page = await services.Reader.ListRunsAsync(s_gitHub, s_gitHubRepository, 1, cancellationToken);

        // Assert
        await Assert.That(page.Runs).IsEquivalentTo(new[] { new HostedRun(7, 3, Commit) }, CollectionOrdering.Matching);
    }

    /// <summary>
    /// Keeps the moment of a time in each form that is admitted: universal time or another offset, with or without
    /// seconds and a fraction of a second.
    /// </summary>
    [Test]
    [Arguments("2026-12-29T08:00:00Z")]
    [Arguments("2026-12-29T08:00:00.000Z")]
    [Arguments("2026-12-29T08:00Z")]
    [Arguments("2026-12-29T10:00:00+02:00")]
    [Arguments("2026-12-29T10:00:00+02")]
    [Arguments("2026-12-29T04:30:00-03:30")]
    public async Task ListRuns_WithATimeInAnAdmittedForm_KeepsTheMoment(string time, CancellationToken cancellationToken)
    {
        // Arrange
        using HostedTestServices services = Services(_ => Json(Page("{" + Required + ",\"created_at\":\"" + time + "\"}")));

        // Act
        HostedRunPage page = await services.Reader.ListRunsAsync(s_gitHub, s_gitHubRepository, 1, cancellationToken);

        // Assert
        await Assert.That(page.Runs).HasSingleItem();
        await Assert.That(page.Runs[0].CreatedAt).IsEqualTo(new DateTimeOffset(2026, 12, 29, 8, 0, 0, TimeSpan.Zero));
    }

    /// <summary>
    /// Leaves out the title of a run and the name of a job and of a step that hold a character which reorders or breaks
    /// the line it is shown in, or nothing but white space. Each boundary of a range is a case.
    /// </summary>
    [Test]
    [Arguments("a\\u061cb")]
    [Arguments("a\\u200eb")]
    [Arguments("a\\u200fb")]
    [Arguments("a\\u202ab")]
    [Arguments("a\\u202cb")]
    [Arguments("a\\u202eb")]
    [Arguments("a\\u2066b")]
    [Arguments("a\\u2067b")]
    [Arguments("a\\u2069b")]
    [Arguments("a\\u2028b")]
    [Arguments("a\\u2029b")]
    [Arguments("  ")]
    public async Task ReadRun_WithTextThatRearrangesItsLine_LeavesItOut(string text, CancellationToken cancellationToken)
    {
        // Arrange
        using HostedTestServices services = NamedServices(text);

        // Act
        HostedRunDetail detail = await services.Reader.ReadRunAsync(s_gitHub, s_gitHubRepository, 7, cancellationToken);

        // Assert
        await Assert.That((detail.Run.Title, detail.Jobs[0].Name, detail.Jobs[0].Steps[0].Name)).IsEqualTo(((string?)null, (string?)null, (string?)null));
    }

    /// <summary>
    /// Leaves out the title of a run and the name of a job and of a step in which no character shows: format characters,
    /// white space, the blank fillers, combining marks and variation selectors, alone or together.
    /// </summary>
    [Test]
    [Arguments("\\u200b")]
    [Arguments("\\u200d\\u200d")]
    [Arguments("\\ufeff")]
    [Arguments("\\u00ad")]
    [Arguments("\\u2060")]
    [Arguments("\\u180e")]
    [Arguments("\\u115f")]
    [Arguments("\\u1160")]
    [Arguments("\\u3164")]
    [Arguments("\\uffa0")]
    [Arguments("\\u2800")]
    [Arguments(" \\u200b\\u3164 ")]
    [Arguments("\\ufe0f")]
    [Arguments("\\ufe0e\\ufe0f")]
    [Arguments("\\u034f")]
    [Arguments("\\udb40\\udd00")]
    [Arguments("\\u180b")]
    [Arguments("\\u17b4\\u17b5")]
    [Arguments("\\u0301")]
    [Arguments("\\u20e3")]
    [Arguments(" \\u0301\\u200b")]
    [Arguments("\\ud834\\udd59")]
    public async Task ReadRun_WithTextThatShowsNothing_LeavesItOut(string text, CancellationToken cancellationToken)
    {
        // Arrange
        using HostedTestServices services = NamedServices(text);

        // Act
        HostedRunDetail detail = await services.Reader.ReadRunAsync(s_gitHub, s_gitHubRepository, 7, cancellationToken);

        // Assert
        await Assert.That((detail.Run.Title, detail.Jobs[0].Name, detail.Jobs[0].Steps[0].Name)).IsEqualTo(((string?)null, (string?)null, (string?)null));
    }

    /// <summary>
    /// Leaves out visible text with a tag character, which a person does not see: hidden letters, the first and the last
    /// character of the range, and an emoji flag that is built from them. The same holds for the code points that
    /// Unicode reserves as ignorable on both sides of the variation selectors beside them: the first and the last of each
    /// range.
    /// </summary>
    [Test]
    [Arguments("a\\udb40\\udc41\\udb40\\udc42")]
    [Arguments("a\\udb40\\udc00b")]
    [Arguments("a\\udb40\\udc7fb")]
    [Arguments("a\\udb40\\udc80b")]
    [Arguments("a\\udb40\\udcffb")]
    [Arguments("a\\udb40\\uddf0b")]
    [Arguments("a\\udb43\\udfffb")]
    [Arguments("\\ud83c\\udff4\\udb40\\udc67\\udb40\\udc62\\udb40\\udc73\\udb40\\udc63\\udb40\\udc74\\udb40\\udc7f")]
    public async Task ReadRun_WithATagCharacter_LeavesTheTextOut(string text, CancellationToken cancellationToken)
    {
        // Arrange
        using HostedTestServices services = NamedServices(text);

        // Act
        HostedRunDetail detail = await services.Reader.ReadRunAsync(s_gitHub, s_gitHubRepository, 7, cancellationToken);

        // Assert
        await Assert.That((detail.Run.Title, detail.Jobs[0].Name, detail.Jobs[0].Steps[0].Name)).IsEqualTo(((string?)null, (string?)null, (string?)null));
    }

    /// <summary>
    /// Leaves out visible text in which a variation selector stands first or directly follows another one: runs that can
    /// carry hidden text, and a pair of each first and last selector of the ranges.
    /// </summary>
    [Test]
    [Arguments("ok\\udb40\\udd00\\udb40\\udd01\\udb40\\udd02\\udb40\\udd03\\udb40\\udd04\\udb40\\udd05\\udb40\\udd06\\udb40\\udd07\\udb40\\udd08\\udb40\\udd09\\udb40\\udd0a\\udb40\\udd0b\\udb40\\udd0c\\udb40\\udd0d\\udb40\\udd0e\\udb40\\udd0f")]
    [Arguments("\\ud83d\\ude80\\ufe00\\ufe01\\ufe02\\ufe03\\ufe04\\ufe05\\ufe06\\ufe07")]
    [Arguments("\\ufe0fok")]
    [Arguments("\\udb40\\udd00ok")]
    [Arguments("a\\ufe0fb\\ufe0f\\ufe0f")]
    [Arguments("a\\ufe00\\ufe00b")]
    [Arguments("a\\ufe0f\\ufe0fb")]
    [Arguments("a\\udb40\\udd00\\udb40\\udd00b")]
    [Arguments("a\\udb40\\uddef\\udb40\\uddefb")]
    [Arguments("a\\u180b\\u180bb")]
    [Arguments("a\\u180d\\u180db")]
    [Arguments("a\\u180f\\u180fb")]
    [Arguments("a\\ufe0f\\udb40\\udd00b")]
    public async Task ReadRun_WithAStrayVariationSelector_LeavesTheTextOut(string text, CancellationToken cancellationToken)
    {
        // Arrange
        using HostedTestServices services = NamedServices(text);

        // Act
        HostedRunDetail detail = await services.Reader.ReadRunAsync(s_gitHub, s_gitHubRepository, 7, cancellationToken);

        // Assert
        await Assert.That((detail.Run.Title, detail.Jobs[0].Name, detail.Jobs[0].Steps[0].Name)).IsEqualTo(((string?)null, (string?)null, (string?)null));
    }

    /// <summary>
    /// Passes on text with a mark or one variation selector on the character before it: an emoji, a keycap, an
    /// ideographic variation, a combining accent and an emoji family. Pairs of the neighbours of the common and the
    /// Mongolian selectors pass too. The neighbours of the ideographic selectors are ignorable code points, which the
    /// test of the tag characters covers.
    /// </summary>
    [Test]
    [Arguments("\\u2764\\ufe0f", "\u2764\uFE0F")]
    [Arguments("1\\ufe0f\\u20e3", "1\uFE0F\u20E3")]
    [Arguments("\\u845b\\udb40\\udd00", "\u845B\U000E0100")]
    [Arguments("e\\u0301", "e\u0301")]
    [Arguments("\\u2764\\ufe0f\\u2764\\ufe0f", "\u2764\uFE0F\u2764\uFE0F")]
    [Arguments("\\ud83d\\udc68\\u200d\\ud83d\\udc69\\u200d\\ud83d\\udc67", "\U0001F468\u200D\U0001F469\u200D\U0001F467")]
    [Arguments("a\\ufdff\\ufdffb", "a\uFDFF\uFDFFb")]
    [Arguments("a\\ufe10\\ufe10b", "a\uFE10\uFE10b")]
    [Arguments("a\\u180a\\u180ab", "a\u180A\u180Ab")]
    [Arguments("a\\u180e\\u180eb", "a\u180E\u180Eb")]
    [Arguments("a\\u1810\\u1810b", "a\u1810\u1810b")]
    public async Task ReadRun_WithAMarkOrASelectorOnItsCharacter_KeepsTheText(string text, string expected, CancellationToken cancellationToken)
    {
        // Arrange
        using HostedTestServices services = NamedServices(text);

        // Act
        HostedRunDetail detail = await services.Reader.ReadRunAsync(s_gitHub, s_gitHubRepository, 7, cancellationToken);

        // Assert
        await Assert.That((detail.Run.Title, detail.Jobs[0].Name, detail.Jobs[0].Steps[0].Name)).IsEqualTo(((string?)expected, (string?)expected, (string?)expected));
    }

    /// <summary>
    /// Passes on text with other format characters: an emoji sequence with its zero-width joiners, a filler inside
    /// visible text, and the neighbours of the characters that are left out.
    /// </summary>
    [Test]
    [Arguments("\\ud83d\\udc68\\u200d\\ud83d\\udcbb", "\U0001F468\u200D\U0001F4BB")]
    [Arguments("a\\u3164b", "a\u3164b")]
    [Arguments("a\\udb3f\\udfffb", "a\U000DFFFFb")]
    [Arguments("a\\udb44\\udc00b", "a\U000E1000b")]
    [Arguments("\\ud83d\\udc68\\u200d\\ud83d\\udcbb ship", "\U0001F468\u200D\U0001F4BB ship")]
    [Arguments("a\\u200c\\u200db", "a\u200C\u200Db")]
    [Arguments("a\\u202fb", "a\u202Fb")]
    [Arguments("a\\u2065b", "a\u2065b")]
    [Arguments("a\\u206ab", "a\u206Ab")]
    public async Task ReadRun_WithOtherFormatCharacters_KeepsTheText(string text, string expected, CancellationToken cancellationToken)
    {
        // Arrange
        using HostedTestServices services = NamedServices(text);

        // Act
        HostedRunDetail detail = await services.Reader.ReadRunAsync(s_gitHub, s_gitHubRepository, 7, cancellationToken);

        // Assert
        await Assert.That((detail.Run.Title, detail.Jobs[0].Name, detail.Jobs[0].Steps[0].Name)).IsEqualTo(((string?)expected, (string?)expected, (string?)expected));
    }

    /// <summary>
    /// Passes on text up to its bound and leaves out longer text: 1,024 UTF-16 units for a name, a path, a title and a
    /// branch, 100 for an event, a status, a conclusion and a login.
    /// </summary>
    [Test]
    [Arguments("name", 1024)]
    [Arguments("path", 1024)]
    [Arguments("display_title", 1024)]
    [Arguments("head_branch", 1024)]
    [Arguments("event", 100)]
    [Arguments("status", 100)]
    [Arguments("conclusion", 100)]
    [Arguments("actor", 100)]
    [Arguments("triggering_actor", 100)]
    public async Task ListRuns_WithLongText_KeepsItUpToItsBound(string member, int bound, CancellationToken cancellationToken)
    {
        // Arrange
        string longest = new('x', bound);
        using HostedTestServices services = Services(_ => Json(Page(With(longest), With(longest + "x"))));

        // Act
        HostedRunPage page = await services.Reader.ListRunsAsync(s_gitHub, s_gitHubRepository, 1, cancellationToken);

        // Assert
        await Assert.That(page.Runs.Select(run => run.WorkflowName ?? run.WorkflowPath ?? run.Title ?? run.Branch ?? run.Event ?? run.Status
            ?? run.Conclusion ?? run.Actor)).IsEquivalentTo(new[] { longest, null }, CollectionOrdering.Matching);

        string With(string text) => "{" + Required + ",\"" + member + "\":"
            + (member.EndsWith("actor", StringComparison.Ordinal) ? "{\"login\":\"" + text + "\"}" : "\"" + text + "\"") + "}";
    }

    /// <summary>
    /// Reads the run and then the jobs of the attempt it states, each request with a credential for the runs of the
    /// repository, and returns each fact of a job and of its steps in its own place.
    /// </summary>
    [Test]
    public async Task ReadRun_ReadsTheRunAndTheJobsOfItsAttempt_WithEachFact(CancellationToken cancellationToken)
    {
        // Arrange
        var source = new RunsCredentials();
        var requests = new List<(string Address, string? Authorization)>();
        using HostedTestServices services = Services(request =>
        {
            requests.Add((request.RequestUri!.AbsoluteUri, request.Headers.Authorization?.Parameter));
            return Json(IsRun(request) ? "{" + Required + ",\"name\":\"Build\"}" : """
                {"total_count":1,"jobs":[{"id":11,"run_id":7,"run_attempt":3,"name":"test","status":"completed","conclusion":"failure",
                "started_at":"2026-12-29T10:00:01Z","completed_at":"2026-12-29T10:00:02Z","steps":[
                {"name":"Set up job","status":"queued","conclusion":"skipped","started_at":"2026-12-29T10:00:03Z","completed_at":"2026-12-29T10:00:04Z"},
                {"number":2}]}]}
                """);
        }, source);

        // Act
        HostedRunDetail detail = await services.Reader.ReadRunAsync(s_gitHub, s_gitHubRepository, 7, cancellationToken);

        // Assert
        await Assert.That(detail.Run).IsEqualTo(new HostedRun(7, 3, Commit) { WorkflowName = "Build" });
        await Assert.That(detail.Jobs).HasSingleItem();
        HostedRunJob job = detail.Jobs[0];
        await Assert.That(job.Id).IsEqualTo(11);
        await Assert.That(job.Name).IsEqualTo("test");
        await Assert.That(job.Status).IsEqualTo("completed");
        await Assert.That(job.Conclusion).IsEqualTo("failure");
        await Assert.That(job.StartedAt).IsEqualTo(new DateTimeOffset(2026, 12, 29, 10, 0, 1, TimeSpan.Zero));
        await Assert.That(job.CompletedAt).IsEqualTo(new DateTimeOffset(2026, 12, 29, 10, 0, 2, TimeSpan.Zero));
        await Assert.That(job.Steps).IsEquivalentTo(new[]
        {
            new HostedRunStep
            {
                Name = "Set up job",
                Status = "queued",
                Conclusion = "skipped",
                StartedAt = new DateTimeOffset(2026, 12, 29, 10, 0, 3, TimeSpan.Zero),
                CompletedAt = new DateTimeOffset(2026, 12, 29, 10, 0, 4, TimeSpan.Zero)
            },
            new HostedRunStep()
        }, CollectionOrdering.Matching);
        await Assert.That(requests).IsEquivalentTo(new (string, string?)[]
        {
            (Root + "/7?exclude_pull_requests=true", Token),
            (JobsRoot + "1", Token)
        }, CollectionOrdering.Matching);
        await Assert.That(source.Asked()).IsEquivalentTo(new[]
        {
            (s_gitHub.Id, ProviderAccessKind.Runs, "42"),
            (s_gitHub.Id, ProviderAccessKind.Runs, "42")
        }, CollectionOrdering.Matching);
    }

    /// <summary>
    /// Reads the pages of the jobs until the announced count is reached and keeps a job that a later page repeats as
    /// it was first seen.
    /// </summary>
    [Test]
    public async Task ReadRun_WithJobsOverTwoPages_ReturnsEachJobOnce(CancellationToken cancellationToken)
    {
        // Arrange
        var requests = new List<string>();
        using HostedTestServices services = Services(request =>
        {
            requests.Add(request.RequestUri!.AbsoluteUri);
            return IsRun(request) ? Json("{" + Required + "}")
                : Json(request.RequestUri.Query.EndsWith("&page=1", StringComparison.Ordinal)
                    ? Jobs(101, Enumerable.Range(1, 100).Select(id => Job(id, "first")))
                    : Jobs(101, [Job(100, "again"), Job(101, "last")]));
        });

        // Act
        HostedRunDetail detail = await services.Reader.ReadRunAsync(s_gitHub, s_gitHubRepository, 7, cancellationToken);

        // Assert
        await Assert.That(detail.Jobs.Select(job => job.Id)).IsEquivalentTo(Enumerable.Range(1, 101).Select(id => (long)id), CollectionOrdering.Matching);
        await Assert.That(detail.Jobs[99].Name).IsEqualTo("first");
        await Assert.That(detail.Jobs[100].Name).IsEqualTo("last");
        await Assert.That(requests).IsEquivalentTo(new[] { Root + "/7?exclude_pull_requests=true", JobsRoot + "1", JobsRoot + "2" }, CollectionOrdering.Matching);
    }

    /// <summary>
    /// Returns every job of a run that was run again in part, also those that keep the number of the earlier attempt
    /// they ran in. Each job states its attempt, so a caller can tell which outcome is an earlier one.
    /// </summary>
    [Test]
    public async Task ReadRun_WithJobsOfAnEarlierAttempt_ReturnsThemToo(CancellationToken cancellationToken)
    {
        // Arrange
        string run = "{" + Required.Replace("\"run_attempt\":3", "\"run_attempt\":2", StringComparison.Ordinal) + "}";
        using HostedTestServices services = Services(request => Json(IsRun(request) ? run : """
            {"total_count":2,"jobs":[{"id":11,"run_id":7,"run_attempt":1,"conclusion":"success"},
            {"id":12,"run_id":7,"run_attempt":2,"conclusion":"failure"}]}
            """));

        // Act
        HostedRunDetail detail = await services.Reader.ReadRunAsync(s_gitHub, s_gitHubRepository, 7, cancellationToken);

        // Assert
        await Assert.That(detail.Run.Attempt).IsEqualTo(2);
        await Assert.That(detail.Jobs.Select(job => (job.Id, job.Attempt, job.Conclusion)))
            .IsEquivalentTo(new (long, long?, string?)[] { (11, 1, "success"), (12, 2, "failure") }, CollectionOrdering.Matching);
    }

    /// <summary>
    /// Keeps the order of GitHub over the pages, whatever the order of the IDs.
    /// </summary>
    [Test]
    public async Task ReadRun_WithJobsInDescendingOrder_KeepsTheOrderOfGitHub(CancellationToken cancellationToken)
    {
        // Arrange
        using HostedTestServices services = Services(request => Json(IsRun(request)
            ? "{" + Required + "}"
            : request.RequestUri!.Query.EndsWith("&page=1", StringComparison.Ordinal)
                ? Jobs(103, Enumerable.Range(4, 100).Reverse().Select(id => Job(id, "job")))
                : Jobs(103, [Job(3, "job"), Job(2, "job"), Job(1, "job")])));

        // Act
        HostedRunDetail detail = await services.Reader.ReadRunAsync(s_gitHub, s_gitHubRepository, 7, cancellationToken);

        // Assert
        await Assert.That(detail.Jobs.Select(job => job.Id))
            .IsEquivalentTo(Enumerable.Range(1, 103).Reverse().Select(id => (long)id), CollectionOrdering.Matching);
    }

    /// <summary>
    /// Refuses a page with more jobs than were asked for, even when it holds exactly the announced number.
    /// </summary>
    [Test]
    public async Task ReadRun_WithMoreJobsThanAPageHolds_IsInvalidMetadata(CancellationToken cancellationToken)
    {
        // Arrange
        using HostedTestServices services = Services(request => Json(IsRun(request)
            ? "{" + Required + "}"
            : Jobs(101, Enumerable.Range(1, 101).Select(id => Job(id, "job")))));

        // Act
        WorkspaceProviderException? failure = await Assert.That(() =>
            services.Reader.ReadRunAsync(s_gitHub, s_gitHubRepository, 7, cancellationToken)).ThrowsExactly<WorkspaceProviderException>();

        // Assert
        await Assert.That(failure!.Failure).IsEqualTo(WorkspaceProviderFailure.InvalidMetadata);
    }

    /// <summary>
    /// Refuses a full page that passes the announced number of jobs, because it cannot be known to be the last one.
    /// </summary>
    [Test]
    public async Task ReadRun_WhoseFullPagePassesTheCount_IsIncomplete(CancellationToken cancellationToken)
    {
        // Arrange
        int sent = 0;
        using HostedTestServices services = Services(request =>
        {
            sent++;
            return Json(IsRun(request) ? "{" + Required + "}" : Jobs(99, Enumerable.Range(1, 100).Select(id => Job(id, "job"))));
        });

        // Act
        WorkspaceProviderException? failure = await Assert.That(() =>
            services.Reader.ReadRunAsync(s_gitHub, s_gitHubRepository, 7, cancellationToken)).ThrowsExactly<WorkspaceProviderException>();

        // Assert
        await Assert.That(failure!.Failure).IsEqualTo(WorkspaceProviderFailure.Unavailable);
        await Assert.That(failure.Message).Contains("did not complete the list of jobs", StringComparison.Ordinal);
        await Assert.That(sent).IsEqualTo(2);
    }

    /// <summary>
    /// Returns a page that is not full and passes the announced number of jobs, because it is the last one.
    /// </summary>
    [Test]
    public async Task ReadRun_WhoseShortPagePassesTheCount_ReturnsEveryJob(CancellationToken cancellationToken)
    {
        // Arrange
        using HostedTestServices services = Services(request => Json(IsRun(request)
            ? "{" + Required + "}"
            : Jobs(98, Enumerable.Range(1, 99).Select(id => Job(id, "job")))));

        // Act
        HostedRunDetail detail = await services.Reader.ReadRunAsync(s_gitHub, s_gitHubRepository, 7, cancellationToken);

        // Assert
        await Assert.That(detail.Jobs.Length).IsEqualTo(99);
    }

    /// <summary>
    /// Stops between two pages of jobs when the caller cancels, without a further request.
    /// </summary>
    [Test]
    public async Task ReadRun_CancelledBetweenPagesOfJobs_SendsNoFurtherRequest(CancellationToken cancellationToken)
    {
        // Arrange
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        int sent = 0;
        using HostedTestServices services = Services(request =>
        {
            sent++;
            return Json(IsRun(request) ? "{" + Required + "}" : Jobs(101, Enumerable.Range(1, 100).Select(id => Job(id, "job"))));
        }, new RunsCredentials(number =>
        {
            if (number == 3)
            {
                stop.Cancel();
            }
        }));

        // Act
        await Assert.That(() => services.Reader.ReadRunAsync(s_gitHub, s_gitHubRepository, 7, stop.Token)).Throws<OperationCanceledException>();

        // Assert
        await Assert.That(sent).IsEqualTo(2);
    }

    /// <summary>
    /// Reads the run with the largest ID by that ID.
    /// </summary>
    [Test]
    public async Task ReadRun_WithTheLargestId_AsksForThatRun(CancellationToken cancellationToken)
    {
        // Arrange
        var requests = new List<string>();
        using HostedTestServices services = Services(request =>
        {
            requests.Add(request.RequestUri!.AbsolutePath);
            return Json(request.RequestUri.AbsolutePath.EndsWith("/jobs", StringComparison.Ordinal)
                ? Jobs(0, [])
                : "{" + Required.Replace("\"id\":7,", "\"id\":9223372036854775807,", StringComparison.Ordinal) + "}");
        });

        // Act
        HostedRunDetail detail = await services.Reader.ReadRunAsync(s_gitHub, s_gitHubRepository, long.MaxValue, cancellationToken);

        // Assert
        await Assert.That(detail.Run.Id).IsEqualTo(long.MaxValue);
        await Assert.That(requests).IsEquivalentTo(new[]
        {
            "/repositories/42/actions/runs/9223372036854775807",
            "/repositories/42/actions/runs/9223372036854775807/attempts/3/jobs"
        }, CollectionOrdering.Matching);
    }

    /// <summary>
    /// Asks for no further page once a full page holds the announced number of jobs.
    /// </summary>
    [Test]
    public async Task ReadRun_WhoseCountIsReachedByAFullPage_ReadsNoFurtherPage(CancellationToken cancellationToken)
    {
        // Arrange
        int sent = 0;
        using HostedTestServices services = Services(request =>
        {
            sent++;
            return Json(IsRun(request) ? "{" + Required + "}" : Jobs(100, Enumerable.Range(1, 100).Select(id => Job(id, "job"))));
        });

        // Act
        HostedRunDetail detail = await services.Reader.ReadRunAsync(s_gitHub, s_gitHubRepository, 7, cancellationToken);

        // Assert
        await Assert.That(detail.Jobs.Length).IsEqualTo(100);
        await Assert.That(sent).IsEqualTo(2);
    }

    /// <summary>
    /// Returns every job of the last page the reader follows, when that page reaches the count.
    /// </summary>
    [Test]
    public async Task ReadRun_WhoseCountIsReachedByTheLastPageTheReaderFollows_ReturnsEveryJob(CancellationToken cancellationToken)
    {
        // Arrange
        int sent = 0;
        using HostedTestServices services = Services(request => Json(IsRun(request)
            ? "{" + Required + "}"
            : Jobs(10_000, Enumerable.Range(100 * sent++ + 1, 100).Select(id => Job(id, "job")))));

        // Act
        HostedRunDetail detail = await services.Reader.ReadRunAsync(s_gitHub, s_gitHubRepository, 7, cancellationToken);

        // Assert
        await Assert.That(detail.Jobs.Length).IsEqualTo(10_000);
        await Assert.That(sent).IsEqualTo(100);
    }

    /// <summary>
    /// Refuses a list of jobs that does not reach its count: one with more pages than the reader follows, one whose
    /// pages repeat, and one that ends early.
    /// </summary>
    [Test]
    [Arguments(100, true, 100)]
    [Arguments(100, false, 2)]
    [Arguments(0, false, 1)]
    public async Task ReadRun_WhoseJobsNeverReachTheCount_IsIncomplete(int jobsPerPage, bool everyPageDiffers, int expectedPages,
        CancellationToken cancellationToken)
    {
        // Arrange
        int pages = 0;
        using HostedTestServices services = Services(request =>
        {
            if (IsRun(request))
            {
                return Json("{" + Required + "}");
            }

            int first = everyPageDiffers ? 100 * pages + 1 : 1;
            pages++;
            return Json(Jobs(10_001, Enumerable.Range(first, jobsPerPage).Select(id => Job(id, "job"))));
        });

        // Act
        WorkspaceProviderException? failure = await Assert.That(() =>
            services.Reader.ReadRunAsync(s_gitHub, s_gitHubRepository, 7, cancellationToken)).ThrowsExactly<WorkspaceProviderException>();

        // Assert
        await Assert.That(failure!.Failure).IsEqualTo(WorkspaceProviderFailure.Unavailable);
        await Assert.That(pages).IsEqualTo(expectedPages);
    }

    /// <summary>
    /// Reports a run that GitHub hides, or whose jobs it hides from the start, as not found, and a later page of jobs
    /// that it hides as an unfinished list.
    /// </summary>
    [Test]
    [Arguments(1, WorkspaceProviderFailure.NotFound)]
    [Arguments(2, WorkspaceProviderFailure.NotFound)]
    [Arguments(3, WorkspaceProviderFailure.Unavailable)]
    public async Task ReadRun_WhoseAnswerIsHidden_IsNotFoundUntilJobsWereRead(int hiddenRequest, WorkspaceProviderFailure expected,
        CancellationToken cancellationToken)
    {
        // Arrange
        int sent = 0;
        using HostedTestServices services = Services(request => ++sent == hiddenRequest
            ? new HttpResponseMessage(HttpStatusCode.NotFound) { Content = new StringContent("{}") }
            : Json(IsRun(request) ? "{" + Required + "}" : Jobs(101, Enumerable.Range(1, 100).Select(id => Job(id, "job")))));

        // Act
        WorkspaceProviderException? failure = await Assert.That(() =>
            services.Reader.ReadRunAsync(s_gitHub, s_gitHubRepository, 7, cancellationToken)).ThrowsExactly<WorkspaceProviderException>();

        // Assert
        await Assert.That(failure!.Failure).IsEqualTo(expected);
        await Assert.That(sent).IsEqualTo(hiddenRequest);
    }

    /// <summary>
    /// Refuses an answer about another run than the one that was asked for, before its jobs are read.
    /// </summary>
    [Test]
    public async Task ReadRun_AnsweredWithAnotherRun_IsUnavailable(CancellationToken cancellationToken)
    {
        // Arrange
        int sent = 0;
        using HostedTestServices services = Services(_ =>
        {
            sent++;
            return Json("{" + Required + "}");
        });

        // Act
        WorkspaceProviderException? failure = await Assert.That(() =>
            services.Reader.ReadRunAsync(s_gitHub, s_gitHubRepository, 8, cancellationToken)).ThrowsExactly<WorkspaceProviderException>();

        // Assert
        await Assert.That(failure!.Failure).IsEqualTo(WorkspaceProviderFailure.Unavailable);
        await Assert.That(failure.Message).Contains("different run", StringComparison.Ordinal);
        await Assert.That(sent).IsEqualTo(1);
    }

    /// <summary>
    /// Refuses a list with a job of another run or of a later attempt, and one with a job or a step that is not usable.
    /// </summary>
    [Test]
    [Arguments("""{"total_count":1,"jobs":[{"id":11,"run_id":8}]}""", WorkspaceProviderFailure.Unavailable)]
    [Arguments("""{"total_count":1,"jobs":[{"id":11,"run_id":7,"run_attempt":4}]}""", WorkspaceProviderFailure.Unavailable)]
    [Arguments("""{"total_count":1,"jobs":[{"id":11,"run_id":7,"run_attempt":"3"}]}""", WorkspaceProviderFailure.InvalidMetadata)]
    [Arguments("""{"total_count":1,"jobs":[{"id":11,"run_id":7,"run_attempt":0}]}""", WorkspaceProviderFailure.InvalidMetadata)]
    [Arguments("""{"total_count":1,"jobs":[{"id":11}]}""", WorkspaceProviderFailure.InvalidMetadata)]
    [Arguments("""{"total_count":1,"jobs":[{"run_id":7}]}""", WorkspaceProviderFailure.InvalidMetadata)]
    [Arguments("""{"total_count":1,"jobs":[{"id":0,"run_id":7}]}""", WorkspaceProviderFailure.InvalidMetadata)]
    [Arguments("""{"total_count":1,"jobs":[7]}""", WorkspaceProviderFailure.InvalidMetadata)]
    [Arguments("""{"total_count":1,"jobs":[{"id":11,"run_id":7,"steps":{}}]}""", WorkspaceProviderFailure.InvalidMetadata)]
    [Arguments("""{"total_count":1,"jobs":[{"id":11,"run_id":7,"steps":[7]}]}""", WorkspaceProviderFailure.InvalidMetadata)]
    [Arguments("""{"total_count":1}""", WorkspaceProviderFailure.InvalidMetadata)]
    [Arguments("""{"jobs":[]}""", WorkspaceProviderFailure.InvalidMetadata)]
    public async Task ReadRun_WithAJobThatDoesNotBelongOrIsNotUsable_IsRefused(string jobs, WorkspaceProviderFailure expected,
        CancellationToken cancellationToken)
    {
        // Arrange
        using HostedTestServices services = Services(request => Json(IsRun(request) ? "{" + Required + "}" : jobs));

        // Act
        WorkspaceProviderException? failure = await Assert.That(() =>
            services.Reader.ReadRunAsync(s_gitHub, s_gitHubRepository, 7, cancellationToken)).ThrowsExactly<WorkspaceProviderException>();

        // Assert
        await Assert.That(failure!.Failure).IsEqualTo(expected);
    }

    /// <summary>
    /// Returns a job for which GitHub states nothing but its identity, with no steps and every other fact null.
    /// </summary>
    [Test]
    [Arguments("")]
    [Arguments(",\"run_attempt\":null,\"steps\":null,\"name\":null,\"status\":null,\"conclusion\":null,\"started_at\":null,\"completed_at\":null")]
    public async Task ReadRun_WithAJobWithoutOptionalFacts_ReturnsIt(string members, CancellationToken cancellationToken)
    {
        // Arrange
        using HostedTestServices services = Services(request => Json(IsRun(request)
            ? "{" + Required + "}"
            : Jobs(1, ["{" + RequiredOfJob + members + "}"])));

        // Act
        HostedRunDetail detail = await services.Reader.ReadRunAsync(s_gitHub, s_gitHubRepository, 7, cancellationToken);

        // Assert
        await Assert.That(detail.Jobs).HasSingleItem();
        HostedRunJob job = detail.Jobs[0];
        await Assert.That(job.Id).IsEqualTo(11);
        await Assert.That(job.Steps).IsEmpty();
        await Assert.That((job.Attempt, job.Name, job.Status, job.Conclusion, job.StartedAt, job.CompletedAt))
            .IsEqualTo(default((long?, string?, string?, string?, DateTimeOffset?, DateTimeOffset?)));
    }

    /// <summary>
    /// Passes on the text of a job and of a step up to its bound and leaves out longer text.
    /// </summary>
    [Test]
    [Arguments("name", 1024)]
    [Arguments("status", 100)]
    [Arguments("conclusion", 100)]
    public async Task ReadRun_WithLongText_KeepsItUpToItsBound(string member, int bound, CancellationToken cancellationToken)
    {
        // Arrange
        string longest = new('x', bound);
        string kept = "\"" + member + "\":\"" + longest + "\"";
        string dropped = "\"" + member + "\":\"" + longest + "x\"";
        using HostedTestServices services = Services(request => Json(IsRun(request)
            ? "{" + Required + "}"
            : Jobs(2, ["{\"id\":11,\"run_id\":7," + kept + ",\"steps\":[{" + kept + "},{" + dropped + "}]}", "{\"id\":12,\"run_id\":7," + dropped + "}"])));

        // Act
        HostedRunDetail detail = await services.Reader.ReadRunAsync(s_gitHub, s_gitHubRepository, 7, cancellationToken);

        // Assert
        await Assert.That(detail.Jobs.Select(job => job.Name ?? job.Status ?? job.Conclusion))
            .IsEquivalentTo(new[] { longest, null }, CollectionOrdering.Matching);
        await Assert.That(detail.Jobs[0].Steps.Select(step => step.Name ?? step.Status ?? step.Conclusion))
            .IsEquivalentTo(new[] { longest, null }, CollectionOrdering.Matching);
    }

    /// <summary>
    /// Passes on a limit with its reason and its wait, on a page of runs and on a later page of jobs, where an answer
    /// that hides the page would be an unfinished list.
    /// </summary>
    [Test]
    [Arguments(true, 1)]
    [Arguments(false, 3)]
    public async Task RunsRead_ThatGitHubLimits_KeepsTheReasonAndTheWait(bool list, int limitedRequest, CancellationToken cancellationToken)
    {
        // Arrange
        int sent = 0;
        using HostedTestServices services = Services(request =>
        {
            if (++sent != limitedRequest)
            {
                return Json(IsRun(request) ? "{" + Required + "}" : Jobs(101, Enumerable.Range(1, 100).Select(id => Job(id, "job"))));
            }

            var limited = new HttpResponseMessage(HttpStatusCode.Forbidden) { Content = new StringContent("{}") };
            limited.Headers.Add("Retry-After", "61");
            return limited;
        });

        // Act
        WorkspaceProviderException? failure = await Assert.That(() => ReadAsync(services, s_gitHub, s_gitHubRepository, list, cancellationToken))
            .ThrowsExactly<WorkspaceProviderException>();

        // Assert
        await Assert.That(failure!.Failure).IsEqualTo(WorkspaceProviderFailure.Unavailable);
        await Assert.That(failure.Reason).IsEqualTo(WorkspaceProviderUnavailableReason.RateLimited);
        await Assert.That(failure.RetryAfter).IsEqualTo(TimeSpan.FromSeconds(61));
        await Assert.That(sent).IsEqualTo(limitedRequest);
    }

    /// <summary>
    /// Reports a hidden page of runs as not found.
    /// </summary>
    [Test]
    public async Task ListRuns_WhoseAnswerIsHidden_IsNotFound(CancellationToken cancellationToken)
    {
        // Arrange
        using HostedTestServices services = Services(_ => new(HttpStatusCode.NotFound) { Content = new StringContent("{}") });

        // Act
        WorkspaceProviderException? failure = await Assert.That(() =>
            services.Reader.ListRunsAsync(s_gitHub, s_gitHubRepository, 1, cancellationToken)).ThrowsExactly<WorkspaceProviderException>();

        // Assert
        await Assert.That(failure!.Failure).IsEqualTo(WorkspaceProviderFailure.NotFound);
    }

    /// <summary>
    /// Passes on why GitHub gave no answer, on the page of runs, on the run, and on the first and a later page of jobs.
    /// </summary>
    [Test]
    [Arguments(true, 1, HttpStatusCode.Unauthorized, WorkspaceProviderUnavailableReason.CredentialRefused)]
    [Arguments(true, 1, HttpStatusCode.Forbidden, WorkspaceProviderUnavailableReason.PermissionDenied)]
    [Arguments(true, 1, HttpStatusCode.InternalServerError, WorkspaceProviderUnavailableReason.Outage)]
    [Arguments(false, 1, HttpStatusCode.Unauthorized, WorkspaceProviderUnavailableReason.CredentialRefused)]
    [Arguments(false, 1, HttpStatusCode.Forbidden, WorkspaceProviderUnavailableReason.PermissionDenied)]
    [Arguments(false, 1, HttpStatusCode.InternalServerError, WorkspaceProviderUnavailableReason.Outage)]
    [Arguments(false, 2, HttpStatusCode.Unauthorized, WorkspaceProviderUnavailableReason.CredentialRefused)]
    [Arguments(false, 2, HttpStatusCode.Forbidden, WorkspaceProviderUnavailableReason.PermissionDenied)]
    [Arguments(false, 2, HttpStatusCode.InternalServerError, WorkspaceProviderUnavailableReason.Outage)]
    [Arguments(false, 3, HttpStatusCode.Unauthorized, WorkspaceProviderUnavailableReason.CredentialRefused)]
    [Arguments(false, 3, HttpStatusCode.Forbidden, WorkspaceProviderUnavailableReason.PermissionDenied)]
    [Arguments(false, 3, HttpStatusCode.InternalServerError, WorkspaceProviderUnavailableReason.Outage)]
    public async Task RunsRead_ThatGitHubDoesNotAnswer_KeepsTheReason(bool list, int failedRequest, HttpStatusCode status,
        WorkspaceProviderUnavailableReason expected, CancellationToken cancellationToken)
    {
        // Arrange
        int sent = 0;
        using HostedTestServices services = Services(request => ++sent == failedRequest
            ? new HttpResponseMessage(status) { Content = new StringContent("{}") }
            : Json(IsRun(request) ? "{" + Required + "}" : Jobs(101, Enumerable.Range(1, 100).Select(id => Job(id, "job")))));

        // Act
        WorkspaceProviderException? failure = await Assert.That(() => ReadAsync(services, s_gitHub, s_gitHubRepository, list, cancellationToken))
            .ThrowsExactly<WorkspaceProviderException>();

        // Assert
        await Assert.That(failure!.Failure).IsEqualTo(WorkspaceProviderFailure.Unavailable);
        await Assert.That(failure.Reason).IsEqualTo(expected);
        await Assert.That(sent).IsEqualTo(failedRequest);
    }

    /// <summary>
    /// Refuses a page of runs, a run and a page of jobs that GitHub answers with another success than a 200, although
    /// the body is one the read could use.
    /// </summary>
    [Test]
    [Arguments(true, 1)]
    [Arguments(false, 1)]
    [Arguments(false, 2)]
    public async Task RunsRead_AnsweredWithAnotherSuccess_IsUnavailable(bool list, int acceptedRequest, CancellationToken cancellationToken)
    {
        // Arrange
        int sent = 0;
        using HostedTestServices services = Services(request =>
        {
            HttpResponseMessage response = Json(list ? Page() : IsRun(request) ? "{" + Required + "}" : Jobs(0, []));
            response.StatusCode = ++sent == acceptedRequest ? HttpStatusCode.Accepted : HttpStatusCode.OK;
            return response;
        });

        // Act
        WorkspaceProviderException? failure = await Assert.That(() => ReadAsync(services, s_gitHub, s_gitHubRepository, list, cancellationToken))
            .ThrowsExactly<WorkspaceProviderException>();

        // Assert
        await Assert.That((failure!.Failure, failure.Reason))
            .IsEqualTo((WorkspaceProviderFailure.Unavailable, WorkspaceProviderUnavailableReason.Unspecified));
        await Assert.That(sent).IsEqualTo(acceptedRequest);
    }

    /// <summary>
    /// Refuses an answer one byte above its cap: 16 MiB for a page of runs, 4 MiB for a run and for a page of its jobs.
    /// </summary>
    [Test]
    [Arguments(true, 1, 16_777_217)]
    [Arguments(false, 1, 4_194_305)]
    [Arguments(false, 2, 4_194_305)]
    public async Task RunsRead_WithAnAnswerAboveItsCap_IsTooLarge(bool list, int largeRequest, int size, CancellationToken cancellationToken)
    {
        // Arrange
        int sent = 0;
        using HostedTestServices services = Services(request =>
        {
            string body = list ? Page() : IsRun(request) ? "{" + Required + "}" : Jobs(0, []);
            return Json(++sent == largeRequest ? body.PadRight(size) : body);
        });

        // Act
        WorkspaceProviderException? failure = await Assert.That(() => ReadAsync(services, s_gitHub, s_gitHubRepository, list, cancellationToken))
            .ThrowsExactly<WorkspaceProviderException>();

        // Assert
        await Assert.That(failure!.Failure).IsEqualTo(WorkspaceProviderFailure.Unavailable);
        await Assert.That(failure.Reason).IsEqualTo(WorkspaceProviderUnavailableReason.ResponseTooLarge);
        await Assert.That(sent).IsEqualTo(largeRequest);
    }

    /// <summary>
    /// Logs a failed read by the template of its route, without the IDs, the query or the credential.
    /// </summary>
    [Test]
    [Arguments(true, 1, "/repositories/{id}/actions/runs answered")]
    [Arguments(false, 1, "/repositories/{id}/actions/runs/{run_id} answered")]
    [Arguments(false, 2, "/repositories/{id}/actions/runs/{run_id}/attempts/{attempt}/jobs answered")]
    public async Task RunsRead_ThatFails_IsLoggedByItsRouteTemplateAlone(bool list, int failedRequest, string expected, CancellationToken cancellationToken)
    {
        // Arrange
        int sent = 0;
        var log = new DesignerProviderTests.CapturedProviderLog();
        using var services = new HostedTestServices(new DesignerProviderTests.CallbackHandler(_ => ++sent == failedRequest
            ? new HttpResponseMessage(HttpStatusCode.InternalServerError) { Content = new StringContent("{}") }
            : Json("{" + Required + "}")), new RunsCredentials(), log);

        // Act
        await Assert.That(() => ReadAsync(services, s_gitHub, s_gitHubRepository, list, cancellationToken))
            .ThrowsExactly<WorkspaceProviderException>();

        // Assert
        await Assert.That(log.Messages).HasSingleItem();
        string entry = string.Join('\n', log.Messages);
        await Assert.That(entry).Contains(expected, StringComparison.Ordinal);
        await Assert.That(entry).DoesNotContain("42", StringComparison.Ordinal);
        await Assert.That(entry).DoesNotContain("per_page", StringComparison.Ordinal);
        await Assert.That(entry).DoesNotContain(Token, StringComparison.Ordinal);
    }

    private static Task ReadAsync(HostedTestServices services, WorkspaceProviderConnection connection, ResolvedHostedRepository repository,
        bool list, CancellationToken cancellationToken) => list
            ? services.Reader.ListRunsAsync(connection, repository, 1, cancellationToken)
            : services.Reader.ReadRunAsync(connection, repository, 7, cancellationToken);

    private static HostedTestServices Services(Func<HttpRequestMessage, HttpResponseMessage> respond, RunsCredentials? source = null) =>
        new(new DesignerProviderTests.CallbackHandler(respond), source ?? new RunsCredentials());

    /// <summary>
    /// Answers a run whose title, only job and only step all carry the text, written as it stands in JSON.
    /// </summary>
    private static HostedTestServices NamedServices(string text) => Services(request => Json(IsRun(request)
        ? "{" + Required + ",\"display_title\":\"" + text + "\"}"
        : Jobs(1, ["{" + RequiredOfJob + ",\"name\":\"" + text + "\",\"steps\":[{\"name\":\"" + text + "\"}]}"])));

    /// <summary>
    /// Counts what is sent to a provider when nothing may be.
    /// </summary>
    private static HostedTestServices Counting(Action sent, RunsCredentials source) => Services(_ =>
    {
        sent();
        return Json("{}");
    }, source);

    private static bool IsRun(HttpRequestMessage request) => request.RequestUri!.AbsolutePath == "/repositories/42/actions/runs/7";

    private static string Page(params string[] runs) => "{\"total_count\":" + Number(runs.Length) + ",\"workflow_runs\":[" + string.Join(',', runs) + "]}";

    private static string Run(int id) => "{" + Required.Replace("\"id\":7,", "\"id\":" + Number(id) + ",", StringComparison.Ordinal) + "}";

    private static string Jobs(int count, IEnumerable<string> jobs) => "{\"total_count\":" + Number(count) + ",\"jobs\":[" + string.Join(',', jobs) + "]}";

    private static string Job(int id, string name) => "{\"id\":" + Number(id) + ",\"run_id\":7,\"run_attempt\":3,\"name\":\"" + name + "\"}";

    private static string Number(int value) => value.ToString(CultureInfo.InvariantCulture);

    private static HttpResponseMessage Json(string body) => new(HttpStatusCode.OK)
    {
        Content = new StringContent(body, Encoding.UTF8, "application/json")
    };

    /// <summary>
    /// Issues a credential per request, as a custom host does, and remembers what it was asked.
    /// </summary>
    /// <param name="asked">Runs with the number of each request before its credential is issued, or null.</param>
    private sealed class RunsCredentials(Action<int>? asked = null) : IProviderCredentials
    {
        private readonly List<ProviderCredentialRequest> _requests = [];

        /// <summary>
        /// Reads what was asked so far: the connection, the access and the repository IDs joined by a comma.
        /// </summary>
        internal (Guid Connection, ProviderAccessKind Access, string Repositories)[] Asked() =>
            _requests.Select(request => (request.Connection.Id, request.Access, string.Join(',', request.NativeRepositoryIds))).ToArray();

        public ProviderCredential ForHost(string provider) =>
            throw new InvalidOperationException("A hosted read never uses the host grant.");

        public ProviderCredential ForConnection(WorkspaceProviderConnection connection) =>
            throw new InvalidOperationException("A hosted read asks with its access and its repositories.");

        public bool IsConfigured(string provider) => false;

        public ValueTask<ProviderCredential> ForConnectionAsync(ProviderCredentialRequest request, CancellationToken cancellationToken)
        {
            _requests.Add(request);
            asked?.Invoke(_requests.Count);
            return ValueTask.FromResult(ProviderCredential.Installation(request.Connection.Provider, Token));
        }
    }
}
