using System.Globalization;
using System.Net;
using System.Text;
using Epic.Workspace.Contracts;
using Epic.Workspace.Data.Providers;

namespace Epic.ContractTests;

/// <summary>
/// Verifies the repository listing that is read one page at a time: what each call asks of the provider and with
/// which credential, where a page starts and ends, and which cursors are refused.
/// </summary>
public sealed class HostedRepositoryPageTests
{
    private const string InstallationToken = "installation-fixture";
    private const string PersonalToken = "personal-fixture";
    private const string InstallationRoute = "https://api.github.com/installation/repositories?per_page=100&page=";
    private const string UserRoute = "https://api.github.com/user/repos?per_page=100&page=";
    private const string AdoRoute = "https://dev.azure.com/approved/_apis/git/repositories?api-version=7.1&includeHidden=false";
    private const string AdoAuthorization = "OnBlcnNvbmFsLWZpeHR1cmU=";
    private const int AdoListingLimit = 16_777_216;

    private static readonly Guid s_workspace = Guid.Parse("20000000-0000-0000-0000-000000000002");
    private static readonly WorkspaceProviderConnection s_gitHub =
        new(Guid.Parse("30000000-0000-0000-0000-000000000003"), s_workspace, "GitHub", new("https://github.com"));
    private static readonly WorkspaceProviderConnection s_ado =
        new(Guid.Parse("40000000-0000-0000-0000-000000000004"), s_workspace, "AzureDevOps", new("https://dev.azure.com/approved"));

    /// <summary>
    /// Reads the first GitHub page on the route of the credential, and the second page of the same route with the
    /// cursor of the first. A short second page ends the list.
    /// </summary>
    [Test]
    [Arguments(true, InstallationRoute, InstallationToken)]
    [Arguments(false, UserRoute, PersonalToken)]
    public async Task GitHub_ListPage_CursorOfAFullPage_ReadsPageTwoOfTheSameRoute(bool installation, string route, string token,
        CancellationToken cancellationToken)
    {
        // Arrange
        var requests = new List<(string Address, string? Authorization)>();
        using HostedTestServices services = GitHub(installation, page => page == 1 ? Enumerable.Range(1, 100) : [101], "101", requests);

        // Act
        HostedRepositoryPage first = await services.Reader.ListPageAsync(s_gitHub, null, cancellationToken);
        HostedRepositoryPage second = await services.Reader.ListPageAsync(s_gitHub, first.NextCursor, cancellationToken);

        // Assert
        await Assert.That(Ids(first)).IsEquivalentTo(Enumerable.Range(1, 100).Select(Number), CollectionOrdering.Matching);
        await Assert.That(first.NextCursor).IsNotNull();
        await Assert.That(second.Repositories.Single()).IsEqualTo(new ResolvedHostedRepository(
            new("github", "https://github.com/owner", "101"), "Owner/repo-101", "repo-101", new("https://github.com/Owner/repo-101.git")));
        await Assert.That(second.NextCursor).IsNull();
        await Assert.That(requests).IsEquivalentTo(new (string, string?)[] { (route + "1", token), (route + "2", token) }, CollectionOrdering.Matching);
    }

    /// <summary>
    /// Ends the list on a page that is not full, and on a full page that reaches the announced count of an
    /// installation. No other request is sent to find that out.
    /// </summary>
    [Test]
    [Arguments(true, 99, "99")]
    [Arguments(true, 100, "100")]
    [Arguments(true, 0, "0")]
    [Arguments(true, 3, "2")]
    [Arguments(false, 99, "0")]
    [Arguments(false, 0, "0")]
    public async Task GitHub_ListPage_ThatCompletesTheList_HasNoCursor(bool installation, int entries, string announced, CancellationToken cancellationToken)
    {
        // Arrange
        var requests = new List<(string Address, string? Authorization)>();
        using HostedTestServices services = GitHub(installation, _ => Enumerable.Range(1, entries), announced, requests);

        // Act
        HostedRepositoryPage page = await services.Reader.ListPageAsync(s_gitHub, null, cancellationToken);

        // Assert
        await Assert.That((page.Repositories.Length, page.NextCursor)).IsEqualTo((entries, (string?)null));
        await Assert.That(requests.Count).IsEqualTo(1);
    }

    /// <summary>
    /// Counts the earlier pages when it compares a later one with the announced count.
    /// </summary>
    [Test]
    public async Task GitHub_ListPage_LaterFullPageThatReachesTheCount_HasNoCursor(CancellationToken cancellationToken)
    {
        // Arrange
        using HostedTestServices services = GitHub(installation: true, page => Enumerable.Range((page - 1) * 100 + 1, 100), "200");
        string? cursor = (await services.Reader.ListPageAsync(s_gitHub, null, cancellationToken)).NextCursor;

        // Act
        HostedRepositoryPage page = await services.Reader.ListPageAsync(s_gitHub, cursor, cancellationToken);

        // Assert
        await Assert.That((page.Repositories.Length, page.NextCursor)).IsEqualTo((100, (string?)null));
    }

    /// <summary>
    /// Ends a user list whose last full page was followed by an empty one.
    /// </summary>
    [Test]
    public async Task GitHub_ListPage_EmptyLaterPage_EndsTheList(CancellationToken cancellationToken)
    {
        // Arrange
        using HostedTestServices services = GitHub(installation: false, page => page == 1 ? Enumerable.Range(1, 100) : []);
        string? cursor = (await services.Reader.ListPageAsync(s_gitHub, null, cancellationToken)).NextCursor;

        // Act
        HostedRepositoryPage page = await services.Reader.ListPageAsync(s_gitHub, cursor, cancellationToken);

        // Assert
        await Assert.That((page.Repositories.Length, page.NextCursor)).IsEqualTo((0, (string?)null));
    }

    /// <summary>
    /// Refuses a list of an installation that ends below the count GitHub announced, on its only page and on a later one.
    /// </summary>
    [Test]
    [Arguments(null, 2, "3")]
    [Arguments(null, 0, "1")]
    [Arguments("installation:2", 1, "102")]
    public async Task GitHub_ListPage_ThatEndsBelowTheAnnouncedCount_IsIncomplete(string? cursor, int entries, string announced,
        CancellationToken cancellationToken)
    {
        // Arrange
        using HostedTestServices services = GitHub(installation: true, _ => Enumerable.Range(1, entries), announced);

        // Act
        WorkspaceProviderException failure = await FailureAsync(services, s_gitHub, cursor, cancellationToken);

        // Assert
        await Assert.That(failure.Failure).IsEqualTo(WorkspaceProviderFailure.Unavailable);
        await Assert.That(failure.Message).Contains("did not complete the repository list");
    }

    /// <summary>
    /// Refuses a full page of an installation that passes the announced count instead of ending the list there.
    /// </summary>
    [Test]
    [Arguments(null, "99")]
    [Arguments(null, "0")]
    [Arguments("installation:2", "199")]
    public async Task GitHub_ListPage_FullPageAboveTheAnnouncedCount_IsIncomplete(string? cursor, string announced, CancellationToken cancellationToken)
    {
        // Arrange
        using HostedTestServices services = GitHub(installation: true, _ => Enumerable.Range(1, 100), announced);

        // Act
        WorkspaceProviderException failure = await FailureAsync(services, s_gitHub, cursor, cancellationToken);

        // Assert
        await Assert.That(failure.Failure).IsEqualTo(WorkspaceProviderFailure.Unavailable);
        await Assert.That(failure.Message).Contains("did not complete the repository list");
    }

    /// <summary>
    /// Refuses a full page of an installation that repeats a repository, whether the count makes it the last page
    /// or not: the list holds fewer repositories than GitHub announced.
    /// </summary>
    [Test]
    [Arguments("100")]
    [Arguments("200")]
    public async Task GitHub_ListPage_FullInstallationPageThatRepeatsARepository_IsIncomplete(string announced, CancellationToken cancellationToken)
    {
        // Arrange
        using HostedTestServices services = GitHub(installation: true, _ => [1, .. Enumerable.Range(1, 99)], announced);

        // Act
        WorkspaceProviderException failure = await FailureAsync(services, s_gitHub, null, cancellationToken);

        // Assert
        await Assert.That(failure.Failure).IsEqualTo(WorkspaceProviderFailure.Unavailable);
        await Assert.That(failure.Message).Contains("did not complete the repository list");
    }

    /// <summary>
    /// Refuses a short page of an installation that repeats a repository, on its only page and on a later one. Its
    /// entries reach the announced count or pass it, and the list still holds fewer repositories than entries.
    /// </summary>
    [Test]
    [Arguments(null, "3")]
    [Arguments(null, "2")]
    [Arguments("installation:2", "103")]
    public async Task GitHub_ListPage_ShortInstallationPageThatRepeatsARepository_IsIncomplete(string? cursor, string announced,
        CancellationToken cancellationToken)
    {
        // Arrange
        using HostedTestServices services = GitHub(installation: true, _ => [1, 1, 2], announced);

        // Act
        WorkspaceProviderException failure = await FailureAsync(services, s_gitHub, cursor, cancellationToken);

        // Assert
        await Assert.That(failure.Failure).IsEqualTo(WorkspaceProviderFailure.Unavailable);
        await Assert.That(failure.Message).Contains("did not complete the repository list");
    }

    /// <summary>
    /// Refuses a page of an installation without a usable count, also a full one: whether there is a next page
    /// depends on the count.
    /// </summary>
    [Test]
    [Arguments(100, "\"101\"")]
    [Arguments(100, "-1")]
    [Arguments(100, "null")]
    [Arguments(1, "1.5")]
    public async Task GitHub_ListPage_WithAMalformedCount_IsInvalidMetadata(int entries, string announced, CancellationToken cancellationToken)
    {
        // Arrange
        using HostedTestServices services = GitHub(installation: true, _ => Enumerable.Range(1, entries), announced);

        // Act
        WorkspaceProviderException failure = await FailureAsync(services, s_gitHub, null, cancellationToken);

        // Assert
        await Assert.That(failure.Failure).IsEqualTo(WorkspaceProviderFailure.InvalidMetadata);
    }

    /// <summary>
    /// Refuses a page with more entries than were asked for, which would break the size a caller relies on.
    /// </summary>
    [Test]
    public async Task GitHub_ListPage_WithMoreThanAPageHolds_IsInvalidMetadata(CancellationToken cancellationToken)
    {
        // Arrange
        using HostedTestServices services = GitHub(installation: false, _ => Enumerable.Range(1, 101));

        // Act
        WorkspaceProviderException failure = await FailureAsync(services, s_gitHub, null, cancellationToken);

        // Assert
        await Assert.That(failure.Failure).IsEqualTo(WorkspaceProviderFailure.InvalidMetadata);
    }

    /// <summary>
    /// Returns a repository once when a page of the user route repeats it, and still counts the page as full.
    /// </summary>
    [Test]
    public async Task GitHub_ListPage_ThatRepeatsARepository_ReturnsItOnceAndGoesOn(CancellationToken cancellationToken)
    {
        // Arrange
        using HostedTestServices services = GitHub(installation: false, _ => [1, .. Enumerable.Range(1, 99)]);

        // Act
        HostedRepositoryPage page = await services.Reader.ListPageAsync(s_gitHub, null, cancellationToken);

        // Assert
        await Assert.That(Ids(page)).IsEquivalentTo(Enumerable.Range(1, 99).Select(Number), CollectionOrdering.Matching);
        await Assert.That(page.NextCursor).IsNotNull();
    }

    /// <summary>
    /// Refuses to continue a list on the other route when the kind of the credential changed since the page before.
    /// </summary>
    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task GitHub_ListPage_CursorOfTheOtherRoute_IsIncompleteAndSendsNothing(bool startsWithInstallation, CancellationToken cancellationToken)
    {
        // Arrange
        var sent = new List<(string Address, string? Authorization)>();
        using HostedTestServices starting = GitHub(startsWithInstallation, _ => Enumerable.Range(1, 100), "200");
        using HostedTestServices continuing = GitHub(!startsWithInstallation, _ => [101], "101", sent);
        string? cursor = (await starting.Reader.ListPageAsync(s_gitHub, null, cancellationToken)).NextCursor;

        // Act
        WorkspaceProviderException failure = await FailureAsync(continuing, s_gitHub, cursor, cancellationToken);

        // Assert
        await Assert.That(failure.Failure).IsEqualTo(WorkspaceProviderFailure.Unavailable);
        await Assert.That(failure.Message).Contains("did not complete the repository list");
        await Assert.That(sent).IsEmpty();
    }

    /// <summary>
    /// Follows a list up to its hundredth page: page 99 still has a next one, a hundredth page that ends the list
    /// is returned, and one that does not is refused instead of ending the list silently.
    /// </summary>
    [Test]
    [Arguments("user:99", false, 100, "0", "user:100")]
    [Arguments("user:100", false, 99, "0", null)]
    [Arguments("installation:99", true, 100, "10000", "installation:100")]
    [Arguments("installation:100", true, 100, "10000", null)]
    public async Task GitHub_ListPage_UpToTheHundredthPage_IsReturned(string cursor, bool installation, int entries, string announced,
        string? expected, CancellationToken cancellationToken)
    {
        // Arrange
        using HostedTestServices services = GitHub(installation, _ => Enumerable.Range(1, entries), announced);

        // Act
        HostedRepositoryPage page = await services.Reader.ListPageAsync(s_gitHub, cursor, cancellationToken);

        // Assert
        await Assert.That((page.Repositories.Length, page.NextCursor)).IsEqualTo((entries, expected));
    }

    /// <summary>
    /// Refuses a full hundredth page that does not end the list.
    /// </summary>
    [Test]
    [Arguments("user:100", false, "0")]
    [Arguments("installation:100", true, "10001")]
    public async Task GitHub_ListPage_HundredthPageThatDoesNotEndTheList_IsIncomplete(string cursor, bool installation, string announced,
        CancellationToken cancellationToken)
    {
        // Arrange
        using HostedTestServices services = GitHub(installation, _ => Enumerable.Range(1, 100), announced);

        // Act
        WorkspaceProviderException failure = await FailureAsync(services, s_gitHub, cursor, cancellationToken);

        // Assert
        await Assert.That(failure.Failure).IsEqualTo(WorkspaceProviderFailure.Unavailable);
        await Assert.That(failure.Message).Contains("did not complete the repository list");
    }

    /// <summary>
    /// Tells a connection that may not list repositories from a list whose later page GitHub hides.
    /// </summary>
    [Test]
    [Arguments(null, "requires an approved workspace credential")]
    [Arguments("user:2", "did not complete the repository list")]
    public async Task GitHub_ListPage_ThatIsHidden_IsUnavailableWithItsReason(string? cursor, string expected, CancellationToken cancellationToken)
    {
        // Arrange
        using HostedTestServices services = Services(installation: false, _ => (HttpStatusCode.NotFound, "{}"));

        // Act
        WorkspaceProviderException failure = await FailureAsync(services, s_gitHub, cursor, cancellationToken);

        // Assert
        await Assert.That(failure.Failure).IsEqualTo(WorkspaceProviderFailure.Unavailable);
        await Assert.That(failure.Message).Contains(expected);
    }

    /// <summary>
    /// Returns over three pages what the whole listing returns for the same endpoint, in the same order.
    /// </summary>
    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task GitHub_ListPage_WalkedToItsEnd_ReturnsWhatTheListingReturns(bool installation, CancellationToken cancellationToken)
    {
        // Arrange
        using HostedTestServices services = GitHub(installation, page => Enumerable.Range((page - 1) * 100 + 1, page < 3 ? 100 : 50), "250");
        ResolvedHostedRepository[] listed = await services.Reader.ListAsync(s_gitHub, cancellationToken);

        // Act
        HostedRepositoryPage[] pages = await WalkThreeAsync(services, s_gitHub, cancellationToken);

        // Assert
        await Assert.That(listed.Length).IsEqualTo(250);
        await Assert.That(pages.SelectMany(page => page.Repositories)).IsEquivalentTo(listed, CollectionOrdering.Matching);
        await Assert.That(pages[2].NextCursor).IsNull();
    }

    /// <summary>
    /// Cuts 250 Azure DevOps repositories, which arrive in another order, into three pages in the order of their
    /// IDs, with one request for each page.
    /// </summary>
    [Test]
    public async Task AzureDevOps_ListPage_CutsTheListInTheOrderOfTheIds(CancellationToken cancellationToken)
    {
        // Arrange
        var requests = new List<(string Address, string? Authorization)>();
        using HostedTestServices services = AzureDevOps(Enumerable.Range(1, 250).Select(number => AdoRepository(number * 77 % 251)), requests);

        // Act
        HostedRepositoryPage[] pages = await WalkThreeAsync(services, s_ado, cancellationToken);

        // Assert
        await Assert.That(Ids(pages[0])).IsEquivalentTo(Enumerable.Range(1, 100).Select(AdoId), CollectionOrdering.Matching);
        await Assert.That(Ids(pages[1])).IsEquivalentTo(Enumerable.Range(101, 100).Select(AdoId), CollectionOrdering.Matching);
        await Assert.That(Ids(pages[2])).IsEquivalentTo(Enumerable.Range(201, 50).Select(AdoId), CollectionOrdering.Matching);
        await Assert.That(pages[2].NextCursor).IsNull();
        await Assert.That(requests).IsEquivalentTo(new (string, string?)[]
        {
            (AdoRoute, AdoAuthorization), (AdoRoute, AdoAuthorization), (AdoRoute, AdoAuthorization)
        }, CollectionOrdering.Matching);
    }

    /// <summary>
    /// Has a next page only when more than 100 repositories remain.
    /// </summary>
    [Test]
    [Arguments(0, 0, false)]
    [Arguments(100, 100, false)]
    [Arguments(101, 100, true)]
    public async Task AzureDevOps_ListPage_HasACursorOnlyWhenMoreRemain(int stored, int expected, bool hasNext, CancellationToken cancellationToken)
    {
        // Arrange
        using HostedTestServices services = AzureDevOps(Enumerable.Range(1, stored).Select(number => AdoRepository(number)));

        // Act
        HostedRepositoryPage page = await services.Reader.ListPageAsync(s_ado, null, cancellationToken);

        // Assert
        await Assert.That((page.Repositories.Length, page.NextCursor is not null)).IsEqualTo((expected, hasNext));
    }

    /// <summary>
    /// Leaves a disabled Azure DevOps repository out of a page without leaving a gap for it.
    /// </summary>
    [Test]
    public async Task AzureDevOps_ListPage_LeavesOutADisabledRepository(CancellationToken cancellationToken)
    {
        // Arrange
        using HostedTestServices services = AzureDevOps(Enumerable.Range(1, 101).Select(number => AdoRepository(number, disabled: number == 50)));

        // Act
        HostedRepositoryPage page = await services.Reader.ListPageAsync(s_ado, null, cancellationToken);

        // Assert
        await Assert.That(Ids(page)).IsEquivalentTo(Enumerable.Range(1, 49).Concat(Enumerable.Range(51, 51)).Select(AdoId), CollectionOrdering.Matching);
        await Assert.That(page.NextCursor).IsNull();
    }

    /// <summary>
    /// Returns a repository once when Azure DevOps answers it twice.
    /// </summary>
    [Test]
    public async Task AzureDevOps_ListPage_ReturnsARepeatedRepositoryOnce(CancellationToken cancellationToken)
    {
        // Arrange
        using HostedTestServices services = AzureDevOps([AdoRepository(2), AdoRepository(1), AdoRepository(2)]);

        // Act
        HostedRepositoryPage page = await services.Reader.ListPageAsync(s_ado, null, cancellationToken);

        // Assert
        await Assert.That(Ids(page)).IsEquivalentTo(new[] { AdoId(1), AdoId(2) }, CollectionOrdering.Matching);
    }

    /// <summary>
    /// Continues after the last repository of the page before, also when that repository is gone.
    /// </summary>
    [Test]
    public async Task AzureDevOps_ListPage_WhoseCursorRepositoryIsGone_ContinuesAfterIt(CancellationToken cancellationToken)
    {
        // Arrange
        using HostedTestServices before = AzureDevOps(Enumerable.Range(1, 102).Select(number => AdoRepository(number)));
        using HostedTestServices after = AzureDevOps(Enumerable.Range(1, 102).Where(number => number != 100).Select(number => AdoRepository(number)));
        string? cursor = (await before.Reader.ListPageAsync(s_ado, null, cancellationToken)).NextCursor;

        // Act
        HostedRepositoryPage page = await after.Reader.ListPageAsync(s_ado, cursor, cancellationToken);

        // Assert
        await Assert.That(Ids(page)).IsEquivalentTo(new[] { AdoId(101), AdoId(102) }, CollectionOrdering.Matching);
    }

    /// <summary>
    /// Accepts an Azure DevOps list of exactly 16 MiB, four times what other metadata may take.
    /// </summary>
    [Test]
    public async Task AzureDevOps_ListPage_AnswerOfTheLimit_IsRead(CancellationToken cancellationToken)
    {
        // Arrange
        using HostedTestServices services = Services(installation: false,
            _ => (HttpStatusCode.OK, AdoList([AdoRepository(1)]).PadRight(AdoListingLimit)));

        // Act
        HostedRepositoryPage page = await services.Reader.ListPageAsync(s_ado, null, cancellationToken);

        // Assert
        await Assert.That(Ids(page)).IsEquivalentTo(new[] { AdoId(1) });
    }

    /// <summary>
    /// Refuses an Azure DevOps list of one byte more than 16 MiB.
    /// </summary>
    [Test]
    public async Task AzureDevOps_ListPage_AnswerOverTheLimit_IsUnavailable(CancellationToken cancellationToken)
    {
        // Arrange
        using HostedTestServices services = Services(installation: false,
            _ => (HttpStatusCode.OK, AdoList([AdoRepository(1)]).PadRight(AdoListingLimit + 1)));

        // Act
        WorkspaceProviderException failure = await FailureAsync(services, s_ado, null, cancellationToken);

        // Assert
        await Assert.That((failure.Failure, failure.Reason))
            .IsEqualTo((WorkspaceProviderFailure.Unavailable, WorkspaceProviderUnavailableReason.ResponseTooLarge));
        await Assert.That(failure.Message).Contains("size limit");
    }

    /// <summary>
    /// Reports an Azure DevOps organization that the connection cannot see as not found, on the first page and on
    /// a later one, because every page reads the whole list.
    /// </summary>
    [Test]
    [Arguments(null)]
    [Arguments("after:abcdef00-0000-0000-0000-000000000006")]
    public async Task AzureDevOps_ListPage_ThatIsHidden_IsNotFound(string? cursor, CancellationToken cancellationToken)
    {
        // Arrange
        using HostedTestServices services = Services(installation: false, _ => (HttpStatusCode.NotFound, "{}"));

        // Act
        WorkspaceProviderException failure = await FailureAsync(services, s_ado, cursor, cancellationToken);

        // Assert
        await Assert.That(failure.Failure).IsEqualTo(WorkspaceProviderFailure.NotFound);
    }

    /// <summary>
    /// Refuses every text that is not exactly a cursor of the provider, before a credential is asked for and
    /// before anything is sent.
    /// </summary>
    [Test]
    [Arguments("GitHub", "")]
    [Arguments("GitHub", " ")]
    [Arguments("GitHub", "2")]
    [Arguments("GitHub", "user:")]
    [Arguments("GitHub", "user:0")]
    [Arguments("GitHub", "user:1")]
    [Arguments("GitHub", "user:-2")]
    [Arguments("GitHub", "user:101")]
    [Arguments("GitHub", "installation:101")]
    [Arguments("GitHub", "user:4294967298")]
    [Arguments("GitHub", "user:02")]
    [Arguments("GitHub", "user:+2")]
    [Arguments("GitHub", "user: 2")]
    [Arguments("GitHub", "user:2 ")]
    [Arguments("GitHub", "user:2\n")]
    [Arguments("GitHub", "User:2")]
    [Arguments("GitHub", "INSTALLATION:2")]
    [Arguments("GitHub", "user:2&visibility=all")]
    [Arguments("GitHub", "user:../orgs/other/repos")]
    [Arguments("GitHub", "orgs/other/repos:2")]
    [Arguments("GitHub", "https://example.test/user/repos?page=2")]
    [Arguments("GitHub", "after:abcdef00-0000-0000-0000-000000000006")]
    [Arguments("AzureDevOps", "")]
    [Arguments("AzureDevOps", " ")]
    [Arguments("AzureDevOps", "user:2")]
    [Arguments("AzureDevOps", "installation:2")]
    [Arguments("AzureDevOps", "after:")]
    [Arguments("AzureDevOps", "abcdef00-0000-0000-0000-000000000006")]
    [Arguments("AzureDevOps", "after:00000000-0000-0000-0000-000000000000")]
    [Arguments("AzureDevOps", "after:ABCDEF00-0000-0000-0000-000000000006")]
    [Arguments("AzureDevOps", "After:abcdef00-0000-0000-0000-000000000006")]
    [Arguments("AzureDevOps", "after:{abcdef00-0000-0000-0000-000000000006}")]
    [Arguments("AzureDevOps", "after:abcdef00000000000000000000000006")]
    [Arguments("AzureDevOps", "after: abcdef00-0000-0000-0000-000000000006")]
    [Arguments("AzureDevOps", "after:abcdef00-0000-0000-0000-000000000006 ")]
    [Arguments("AzureDevOps", "after:abcdef00-0000-0000-0000-000000000006/refs")]
    [Arguments("AzureDevOps", "https://dev.azure.com/other")]
    public async Task ListPage_CursorThatWasNeverIssued_IsRefusedBeforeAnyUse(string provider, string cursor, CancellationToken cancellationToken)
    {
        // Arrange
        using HostedTestServices services = RefusingEveryUse();

        // Act
        WorkspaceProviderException failure = await FailureAsync(services, provider == "GitHub" ? s_gitHub : s_ado, cursor, cancellationToken);

        // Assert
        await Assert.That(failure.Failure).IsEqualTo(WorkspaceProviderFailure.InvalidRequest);
    }

    /// <summary>
    /// Refuses a cursor far longer than any the reader writes, before any use of it.
    /// </summary>
    [Test]
    [Arguments("GitHub", "user:")]
    [Arguments("AzureDevOps", "after:")]
    public async Task ListPage_CursorThatIsTooLong_IsRefusedBeforeAnyUse(string provider, string start, CancellationToken cancellationToken)
    {
        // Arrange
        using HostedTestServices services = RefusingEveryUse();
        string cursor = start + new string('0', 100_000) + "2";

        // Act
        WorkspaceProviderException failure = await FailureAsync(services, provider == "GitHub" ? s_gitHub : s_ado, cursor, cancellationToken);

        // Assert
        await Assert.That(failure.Failure).IsEqualTo(WorkspaceProviderFailure.InvalidRequest);
    }

    /// <summary>
    /// Refuses a connection of a provider without hosted repositories.
    /// </summary>
    [Test]
    public async Task ListPage_UnsupportedProvider_IsRefusedBeforeAnyUse(CancellationToken cancellationToken)
    {
        // Arrange
        using HostedTestServices services = RefusingEveryUse();

        // Act
        WorkspaceProviderException failure = await FailureAsync(services, s_gitHub with { Provider = "GitLab" }, null, cancellationToken);

        // Assert
        await Assert.That(failure.Failure).IsEqualTo(WorkspaceProviderFailure.InvalidRequest);
    }

    private static async Task<WorkspaceProviderException> FailureAsync(HostedTestServices services, WorkspaceProviderConnection connection,
        string? cursor, CancellationToken cancellationToken) =>
        (await Assert.That(() => services.Reader.ListPageAsync(connection, cursor, cancellationToken)).ThrowsExactly<WorkspaceProviderException>())!;

    /// <summary>
    /// Reads three pages, each with the cursor of the one before.
    /// </summary>
    private static async Task<HostedRepositoryPage[]> WalkThreeAsync(HostedTestServices services, WorkspaceProviderConnection connection,
        CancellationToken cancellationToken)
    {
        HostedRepositoryPage first = await services.Reader.ListPageAsync(connection, null, cancellationToken);
        await Assert.That(first.NextCursor).IsNotNull();
        HostedRepositoryPage second = await services.Reader.ListPageAsync(connection, first.NextCursor, cancellationToken);
        await Assert.That(second.NextCursor).IsNotNull();
        return [first, second, await services.Reader.ListPageAsync(connection, second.NextCursor, cancellationToken)];
    }

    /// <summary>
    /// Answers each GitHub page with the repositories of the given numbers, in the shape of the route that was asked.
    /// </summary>
    /// <param name="installation">Whether the credential is of an installation or a personal token.</param>
    /// <param name="page">Names the repositories of a page.</param>
    /// <param name="announced">The raw value of <c>total_count</c>, which only the route of an installation carries.</param>
    /// <param name="requests">Receives the address and the credential of each request.</param>
    private static HostedTestServices GitHub(bool installation, Func<int, IEnumerable<int>> page, string announced = "0",
        List<(string Address, string? Authorization)>? requests = null) =>
        Services(installation, address =>
        {
            int number = int.Parse(address.Query.Split('=')[^1], CultureInfo.InvariantCulture);
            string entries = "[" + string.Join(',', page(number).Select(id =>
                $$$"""{"id":{{{Number(id)}}},"name":"repo-{{{Number(id)}}}","owner":{"login":"Owner"}}""")) + "]";
            return (HttpStatusCode.OK, address.AbsolutePath == "/installation/repositories"
                ? $$"""{"total_count":{{announced}},"repositories":{{entries}}}"""
                : entries);
        }, requests);

    private static HostedTestServices AzureDevOps(IEnumerable<string> repositories, List<(string Address, string? Authorization)>? requests = null)
    {
        string list = AdoList(repositories);
        return Services(installation: false, _ => (HttpStatusCode.OK, list), requests);
    }

    private static HostedTestServices Services(bool installation, Func<Uri, (HttpStatusCode Status, string Body)> respond,
        List<(string Address, string? Authorization)>? requests = null) =>
        new(new DesignerProviderTests.CallbackHandler(request =>
        {
            requests?.Add((request.RequestUri!.AbsoluteUri, request.Headers.Authorization?.Parameter));
            (HttpStatusCode status, string body) = respond(request.RequestUri!);
            return new HttpResponseMessage(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
        }), new SingleCredential(connection => installation
            ? ProviderCredential.Installation(connection.Provider, InstallationToken)
            : ProviderCredential.PersonalToken(connection.Provider, ProviderGrant.Workspace, PersonalToken)));

    /// <summary>
    /// Fails the test on every request to a provider and on every request for a credential.
    /// </summary>
    private static HostedTestServices RefusingEveryUse() => new(new DesignerProviderTests.CallbackHandler(_ =>
        Task.FromException<HttpResponseMessage>(new InvalidOperationException("A refused cursor may not contact a provider."))),
        new SingleCredential(_ => throw new InvalidOperationException("A refused cursor may not ask for a credential.")));

    private static string AdoList(IEnumerable<string> repositories) => $$"""{"value":[{{string.Join(',', repositories)}}]}""";

    private static string AdoRepository(int number, bool disabled = false) =>
        $$$"""{"id":"{{{AdoId(number)}}}","name":"repo-{{{Number(number)}}}","isDisabled":{{{(disabled ? "true" : "false")}}},"project":{"name":"Finance"}}""";

    private static string AdoId(int number) => number.ToString("x8", CultureInfo.InvariantCulture) + "-0000-0000-0000-000000000001";

    private static string[] Ids(HostedRepositoryPage page) => page.Repositories.Select(repository => repository.Identity.NativeRepositoryId).ToArray();

    private static string Number(int value) => value.ToString(CultureInfo.InvariantCulture);

    /// <summary>
    /// Issues one kind of credential for a listing, and fails a read that asks for any other access.
    /// </summary>
    private sealed class SingleCredential(Func<WorkspaceProviderConnection, ProviderCredential> issue) : IProviderCredentials
    {
        public ProviderCredential ForHost(string provider) =>
            throw new InvalidOperationException("A hosted read never uses the host grant.");

        public ProviderCredential ForConnection(WorkspaceProviderConnection connection) =>
            throw new InvalidOperationException("A hosted read asks with its access and its repositories.");

        public bool IsConfigured(string provider) => false;

        public ValueTask<ProviderCredential> ForConnectionAsync(ProviderCredentialRequest request, CancellationToken cancellationToken) =>
            request is { Access: ProviderAccessKind.Discover, NativeRepositoryIds: [] }
                ? ValueTask.FromResult(issue(request.Connection))
                : throw new InvalidOperationException("A listing asks to discover repositories it does not know yet.");
    }
}
