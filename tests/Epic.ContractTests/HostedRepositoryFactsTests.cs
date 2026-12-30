using System.Net;
using System.Text;
using Epic.Workspace.Contracts;
using Epic.Workspace.Data.Providers;

namespace Epic.ContractTests;

/// <summary>
/// Verifies who owns a found repository, who can see it and whether it is disabled, as each provider states it
/// to a listing, a find by locator and a find by ID, what the origin of a disabled repository answers, and that no
/// other read is made of one.
/// </summary>
public sealed class HostedRepositoryFactsTests
{
    private const string Token = "workspace-fixture";
    private const string Commit = "1111111111111111111111111111111111111111";
    private const string Listing = "listing";
    private const string ByLocator = "locator";
    private const string ById = "id";
    private const string AdoId = "10000000-0000-0000-0000-000000000001";
    private const string AdoOtherId = "50000000-0000-0000-0000-000000000005";
    private const string AdoProjectId = "abcdef00-0000-0000-0000-000000000006";
    private const string GitHubList = "https://api.github.com/user/repos?per_page=100&page=1";
    private const string GitHubByName = "https://api.github.com/repos/Owner/ledger";
    private const string GitHubById = "https://api.github.com/repositories/42";
    private const string AdoList = "https://dev.azure.com/approved/_apis/git/repositories?api-version=7.1&includeHidden=false";
    private const string AdoByName = "https://dev.azure.com/approved/Finance/_apis/git/repositories/Ledger?api-version=7.1&";
    private const string AdoById = "https://dev.azure.com/approved/_apis/git/repositories/" + AdoId + "?api-version=7.1&";
    private const string GitHubOrigin = "https://github.com/Owner/ledger.git";
    private const string AdoOrigin = "https://dev.azure.com/approved/Finance/_git/Ledger";
    private const string GitHubCodePath = "/repositories/42/branches";
    private const string AdoCodePath = "/approved/_apis/git/repositories/" + AdoId + "/refs";
    private const string GitHubCode = "https://api.github.com" + GitHubCodePath + "?per_page=1";
    private const string AdoCode = "https://dev.azure.com" + AdoCodePath + "?api-version=7.1&$top=1";

    private static readonly Guid s_workspace = Guid.Parse("20000000-0000-0000-0000-000000000002");
    private static readonly WorkspaceProviderConnection s_gitHub =
        new(Guid.Parse("30000000-0000-0000-0000-000000000003"), s_workspace, "GitHub", new("https://github.com"));
    private static readonly WorkspaceProviderConnection s_ado =
        new(Guid.Parse("40000000-0000-0000-0000-000000000004"), s_workspace, "AzureDevOps", new("https://dev.azure.com/approved"));

    /// <summary>
    /// Returns the three facts of a GitHub repository from every read that finds one, each from its own member.
    /// </summary>
    [Test]
    [Arguments(Listing, GitHubList)]
    [Arguments(ByLocator, GitHubByName)]
    [Arguments(ById, GitHubById)]
    public async Task GitHub_FoundRepository_CarriesItsFacts(string read, string address, CancellationToken cancellationToken)
    {
        // Arrange
        var requests = new List<(string Address, string? Authorization)>();
        using HostedTestServices services = GitHub(GitHubRepository("\"id\":77,", "\"private\":false,\"visibility\":\"public\",\"disabled\":false,"),
            requests);

        // Act
        ResolvedHostedRepository repository = await ReadAsync(services, s_gitHub, read, "Owner/ledger", "42", cancellationToken);

        // Assert
        await Assert.That(repository).IsEqualTo(new ResolvedHostedRepository(new("github", "https://github.com/owner", "42"),
            "Owner/ledger", "ledger", new("https://github.com/Owner/ledger.git"))
        {
            OwnerId = "77",
            Visibility = HostedRepositoryVisibility.Public,
            IsDisabled = false
        });
        await Assert.That(requests[0]).IsEqualTo((address, Token));
    }

    /// <summary>
    /// Returns the facts of an Azure DevOps repository from every read that finds one, with the project as its owner.
    /// </summary>
    [Test]
    [Arguments(Listing, AdoList)]
    [Arguments(ByLocator, AdoByName)]
    [Arguments(ById, AdoById)]
    public async Task AzureDevOps_FoundRepository_CarriesItsFacts(string read, string address, CancellationToken cancellationToken)
    {
        // Arrange
        var requests = new List<(string Address, string? Authorization)>();
        using HostedTestServices services = AzureDevOps(
            AdoRepository($"\"id\":\"{AdoProjectId}\",\"visibility\":\"public\",", "\"isDisabled\":false,"), requests);

        // Act
        ResolvedHostedRepository repository = await ReadAsync(services, s_ado, read, "Finance/Ledger", AdoId, cancellationToken);

        // Assert
        await Assert.That(repository).IsEqualTo(new ResolvedHostedRepository(new("ado", "https://dev.azure.com/approved", AdoId),
            "Finance/Ledger", "Ledger", new("https://dev.azure.com/approved/Finance/_git/Ledger"))
        {
            OwnerId = AdoProjectId,
            Visibility = HostedRepositoryVisibility.Public,
            IsDisabled = false
        });
        await Assert.That(requests[0]).IsEqualTo((address, Convert.ToBase64String(Encoding.ASCII.GetBytes(":" + Token))));
    }

    /// <summary>
    /// Calls a GitHub repository public only when neither of its two statements says otherwise.
    /// </summary>
    [Test]
    [Arguments("\"private\":false,", HostedRepositoryVisibility.Public)]
    [Arguments("\"private\":false,\"visibility\":\"public\",", HostedRepositoryVisibility.Public)]
    [Arguments("\"private\":false,\"visibility\":\"internal\",", HostedRepositoryVisibility.Private)]
    [Arguments("\"private\":false,\"visibility\":\"private\",", HostedRepositoryVisibility.Private)]
    [Arguments("\"private\":false,\"visibility\":\"Public\",", HostedRepositoryVisibility.Private)]
    [Arguments("\"private\":false,\"visibility\":\"\",", HostedRepositoryVisibility.Private)]
    [Arguments("\"private\":true,", HostedRepositoryVisibility.Private)]
    [Arguments("\"private\":true,\"visibility\":\"public\",", HostedRepositoryVisibility.Private)]
    [Arguments("\"private\":true,\"visibility\":7,", HostedRepositoryVisibility.Private)]
    [Arguments("\"private\":false,\"visibility\":null,", null)]
    [Arguments("\"private\":false,\"visibility\":7,", null)]
    [Arguments("\"private\":false,\"visibility\":\"\\ud800\",", null)]
    [Arguments("", null)]
    [Arguments("\"visibility\":\"public\",", null)]
    [Arguments("\"private\":null,\"visibility\":\"public\",", null)]
    [Arguments("\"private\":\"false\",\"visibility\":\"public\",", null)]
    [Arguments("\"private\":0,\"visibility\":\"public\",", null)]
    public async Task GitHub_Visibility_FollowsBothStatements(string members, HostedRepositoryVisibility? expected, CancellationToken cancellationToken)
    {
        // Arrange
        using HostedTestServices services = GitHub(GitHubRepository("", members));

        // Act
        ResolvedHostedRepository repository = await services.Reader.ResolveByIdAsync(s_gitHub, "42", cancellationToken);

        // Assert
        await Assert.That(repository.Visibility).IsEqualTo(expected);
    }

    /// <summary>
    /// Calls an Azure DevOps repository public only when its project states the documented text.
    /// </summary>
    [Test]
    [Arguments("\"visibility\":\"public\",", HostedRepositoryVisibility.Public)]
    [Arguments("\"visibility\":\"private\",", HostedRepositoryVisibility.Private)]
    [Arguments("\"visibility\":\"organization\",", HostedRepositoryVisibility.Private)]
    [Arguments("\"visibility\":\"Public\",", HostedRepositoryVisibility.Private)]
    [Arguments("\"visibility\":\"\",", HostedRepositoryVisibility.Private)]
    [Arguments("", null)]
    [Arguments("\"visibility\":null,", null)]
    [Arguments("\"visibility\":1,", null)]
    [Arguments("\"visibility\":\"\\ud800\",", null)]
    public async Task AzureDevOps_Visibility_IsThatOfTheProject(string member, HostedRepositoryVisibility? expected, CancellationToken cancellationToken)
    {
        // Arrange
        using HostedTestServices services = AzureDevOps(AdoRepository(member, ""));

        // Act
        ResolvedHostedRepository repository = await services.Reader.ResolveByIdAsync(s_ado, AdoId, cancellationToken);

        // Assert
        await Assert.That(repository.Visibility).IsEqualTo(expected);
    }

    /// <summary>
    /// Passes on the ID of a GitHub account when it is a positive whole number, and finds the repository without one.
    /// </summary>
    [Test]
    [Arguments("\"id\":1,", "1")]
    [Arguments("\"id\":9223372036854775807,", "9223372036854775807")]
    [Arguments("\"id\":9223372036854775808,", null)]
    [Arguments("\"id\":0,", null)]
    [Arguments("\"id\":-77,", null)]
    [Arguments("\"id\":7.5,", null)]
    [Arguments("\"id\":\"77\",", null)]
    [Arguments("\"id\":null,", null)]
    [Arguments("", null)]
    public async Task GitHub_OwnerId_IsAPositiveNumberOrNull(string member, string? expected, CancellationToken cancellationToken)
    {
        // Arrange
        using HostedTestServices services = GitHub(GitHubRepository(member, ""));

        // Act
        ResolvedHostedRepository repository = await services.Reader.ResolveByIdAsync(s_gitHub, "42", cancellationToken);

        // Assert
        await Assert.That(repository.OwnerId).IsEqualTo(expected);
    }

    /// <summary>
    /// Passes on the ID of an Azure DevOps project in one form, and finds the repository without a valid one.
    /// </summary>
    [Test]
    [Arguments("\"id\":\"ABCDEF00-0000-0000-0000-000000000006\",", AdoProjectId)]
    [Arguments("\"id\":\"{abcdef00-0000-0000-0000-000000000006}\",", AdoProjectId)]
    [Arguments("\"id\":\"abcdef00000000000000000000000006\",", AdoProjectId)]
    [Arguments("\"id\":\"00000000-0000-0000-0000-000000000000\",", null)]
    [Arguments("\"id\":\"finance\",", null)]
    [Arguments("\"id\":\"\",", null)]
    [Arguments("\"id\":\"\\ud800\",", null)]
    [Arguments("\"id\":77,", null)]
    [Arguments("", null)]
    public async Task AzureDevOps_OwnerId_IsAProjectIdOrNull(string member, string? expected, CancellationToken cancellationToken)
    {
        // Arrange
        using HostedTestServices services = AzureDevOps(AdoRepository(member, ""));

        // Act
        ResolvedHostedRepository repository = await services.Reader.ResolveByIdAsync(s_ado, AdoId, cancellationToken);

        // Assert
        await Assert.That(repository.OwnerId).IsEqualTo(expected);
    }

    /// <summary>
    /// Counts a repository as usable when its provider does not say that it is disabled.
    /// </summary>
    [Test]
    [Arguments("GitHub")]
    [Arguments("AzureDevOps")]
    public async Task IsDisabled_WhenNotStated_IsFalse(string provider, CancellationToken cancellationToken)
    {
        // Arrange
        (WorkspaceProviderConnection connection, string id) = Target(provider);
        using HostedTestServices services = provider == "GitHub" ? GitHub(GitHubRepository("", "")) : AzureDevOps(AdoRepository("", ""));

        // Act
        ResolvedHostedRepository repository = await services.Reader.ResolveByIdAsync(connection, id, cancellationToken);

        // Assert
        await Assert.That(repository.IsDisabled).IsFalse();
    }

    /// <summary>
    /// Refuses a repository whose flag is not a boolean instead of taking it for one that can be used.
    /// </summary>
    [Test]
    [Arguments("GitHub", "\"true\"")]
    [Arguments("GitHub", "null")]
    [Arguments("AzureDevOps", "\"true\"")]
    [Arguments("AzureDevOps", "null")]
    public async Task IsDisabled_ThatIsNoBoolean_IsInvalidMetadata(string provider, string value, CancellationToken cancellationToken)
    {
        // Arrange
        (WorkspaceProviderConnection connection, string id) = Target(provider);
        using HostedTestServices services = provider == "GitHub"
            ? GitHub(GitHubRepository("", $"\"disabled\":{value},"))
            : AzureDevOps(AdoRepository("", $"\"isDisabled\":{value},"));

        // Act
        WorkspaceProviderException? failure = await Assert.That(() => services.Reader.ResolveByIdAsync(connection, id, cancellationToken))
            .ThrowsExactly<WorkspaceProviderException>();

        // Assert
        await Assert.That(failure!.Failure).IsEqualTo(WorkspaceProviderFailure.InvalidMetadata);
    }

    /// <summary>
    /// Leaves a disabled Azure DevOps repository out of the listing and keeps the ones around it in their order.
    /// </summary>
    [Test]
    public async Task AzureDevOps_Listing_LeavesOutADisabledRepository(CancellationToken cancellationToken)
    {
        // Arrange
        string disabled = AdoRepository("", "\"isDisabled\":true,");
        using HostedTestServices services = AzureDevOps(
            $"{AdoRepository("", "", AdoOtherId, "Stock")},{disabled},{AdoRepository("", "", AdoProjectId, "Archive")}");

        // Act
        ResolvedHostedRepository[] repositories = await services.Reader.ListAsync(s_ado, cancellationToken);

        // Assert
        await Assert.That(repositories.Select(repository => repository.Locator))
            .IsEquivalentTo(new[] { "Finance/Stock", "Finance/Archive" }, CollectionOrdering.Matching);
    }

    /// <summary>
    /// Lists a disabled GitHub repository with the flag, between the ones around it, which do not carry it.
    /// </summary>
    [Test]
    public async Task GitHub_Listing_KeepsADisabledRepositoryWithItsFlag(CancellationToken cancellationToken)
    {
        // Arrange
        using HostedTestServices services = GitHub(
            $"{GitHubRepository("", "", 41, "stock")},{GitHubRepository("", "\"disabled\":true,")},{GitHubRepository("", "", 43, "archive")}");

        // Act
        ResolvedHostedRepository[] repositories = await services.Reader.ListAsync(s_gitHub, cancellationToken);

        // Assert
        await Assert.That(repositories.Select(repository => (repository.Locator, repository.IsDisabled)))
            .IsEquivalentTo(new[] { ("Owner/stock", false), ("Owner/ledger", true), ("Owner/archive", false) }, CollectionOrdering.Matching);
    }

    /// <summary>
    /// Fails the find of a disabled repository with a reason of its own and does not ask for its code. A caller takes
    /// a find as proof that the code can be read. The provider refuses that read, and the credential source would
    /// drop a good token for it.
    /// </summary>
    [Test]
    [Arguments("GitHub", ByLocator, GitHubByName)]
    [Arguments("GitHub", ById, GitHubById)]
    [Arguments("AzureDevOps", ByLocator, AdoByName)]
    [Arguments("AzureDevOps", ById, AdoById)]
    public async Task Find_DisabledRepository_FailsAsDisabledWithoutACodeRead(string provider, string read, string address,
        CancellationToken cancellationToken)
    {
        // Arrange
        (WorkspaceProviderConnection connection, string id) = Target(provider);
        var requests = new List<(string Address, string? Authorization)>();
        RecordingCredentialSource credentials = Recording(provider);
        using HostedTestServices services = RefusingCode(provider, isDisabled: true, credentials, requests);

        // Act
        WorkspaceProviderException? failure = await Assert.That(() =>
            ReadAsync(services, connection, read, Locator(provider), id, cancellationToken)).ThrowsExactly<WorkspaceProviderException>();

        // Assert
        await Assert.That((failure!.Failure, failure.Reason))
            .IsEqualTo((WorkspaceProviderFailure.Unavailable, WorkspaceProviderUnavailableReason.RepositoryDisabled));
        await Assert.That(requests.Select(request => request.Address)).IsEquivalentTo(new[] { address }, CollectionOrdering.Matching);
        await Assert.That(credentials.Refusals).IsEmpty();
    }

    /// <summary>
    /// Still reads the code of a repository that is not disabled, and reports the refusal of that read.
    /// </summary>
    [Test]
    [Arguments("GitHub", ByLocator, GitHubByName, GitHubCode)]
    [Arguments("GitHub", ById, GitHubById, GitHubCode)]
    [Arguments("AzureDevOps", ByLocator, AdoByName, AdoCode)]
    [Arguments("AzureDevOps", ById, AdoById, AdoCode)]
    public async Task Find_RepositoryWhoseCodeIsRefused_IsUnavailable(string provider, string read, string address, string code,
        CancellationToken cancellationToken)
    {
        // Arrange
        (WorkspaceProviderConnection connection, string id) = Target(provider);
        var requests = new List<(string Address, string? Authorization)>();
        RecordingCredentialSource credentials = Recording(provider);
        using HostedTestServices services = RefusingCode(provider, isDisabled: false, credentials, requests);

        // Act
        WorkspaceProviderException? failure = await Assert.That(() =>
            ReadAsync(services, connection, read, Locator(provider), id, cancellationToken)).ThrowsExactly<WorkspaceProviderException>();

        // Assert
        await Assert.That((failure!.Failure, failure.Reason))
            .IsEqualTo((WorkspaceProviderFailure.Unavailable, WorkspaceProviderUnavailableReason.PermissionDenied));
        await Assert.That(requests.Select(request => request.Address)).IsEquivalentTo(new[] { address, code }, CollectionOrdering.Matching);
        await Assert.That(credentials.Refusals.Single()).IsSameReferenceAs(credentials.Issued);
    }

    /// <summary>
    /// Returns the identity of an origin whose repository is disabled and marks it, from the find alone. A caller
    /// compares the identity first, so a mismatch is not hidden, and then reads no code of the repository.
    /// </summary>
    [Test]
    [Arguments("GitHub", GitHubOrigin, GitHubByName)]
    [Arguments("AzureDevOps", AdoOrigin, AdoByName)]
    public async Task ResolveOrigin_DisabledRepository_ReturnsTheMarkedIdentityFromTheFindAlone(string provider, string origin, string address,
        CancellationToken cancellationToken)
    {
        // Arrange
        (WorkspaceProviderConnection connection, string id) = Target(provider);
        var requests = new List<(string Address, string? Authorization)>();
        RecordingCredentialSource credentials = Recording(provider);
        using HostedTestServices services = RefusingCode(provider, isDisabled: true, credentials, requests);

        // Act
        HostedRemoteIdentity? identity = await services.Reader.ResolveOriginAsync(connection, origin, cancellationToken);

        // Assert
        await Assert.That((identity?.Identity.NativeRepositoryId, identity?.Locator, identity?.IsDisabled)).IsEqualTo((id, Locator(provider), true));
        await Assert.That(requests.Select(request => request.Address)).IsEquivalentTo(new[] { address }, CollectionOrdering.Matching);
        await Assert.That(credentials.Refusals).IsEmpty();
    }

    /// <summary>
    /// Refuses each read of a repository that a listing returned as disabled before a credential is asked for and before
    /// anything is sent.
    /// </summary>
    [Test]
    [MatrixDataSource]
    public async Task Read_OfADisabledRepository_FailsAsDisabledBeforeAnythingIsUsed([Matrix("GitHub", "AzureDevOps")] string provider,
        [Matrix("branches", "head", "tree", "files", "runs", "run")] string read, CancellationToken cancellationToken)
    {
        // Arrange
        (WorkspaceProviderConnection connection, string id) = Target(provider);
        var requests = new List<(string Address, string? Authorization)>();
        RecordingCredentialSource credentials = Recording(provider);
        using HostedTestServices services = RefusingCode(provider, isDisabled: true, credentials, requests);
        var repository = new ResolvedHostedRepository(new(provider == "GitHub" ? "github" : "ado", "https://github.com/owner", id),
            Locator(provider), "ledger", new("https://github.com/Owner/ledger.git"))
        {
            IsDisabled = true
        };

        // Act
        WorkspaceProviderException? failure = await Assert.That(() =>
            ReadCodeAsync(services.Reader, connection, repository, read, cancellationToken)).ThrowsExactly<WorkspaceProviderException>();

        // Assert
        await Assert.That((failure!.Failure, failure.Reason))
            .IsEqualTo((WorkspaceProviderFailure.Unavailable, WorkspaceProviderUnavailableReason.RepositoryDisabled));
        await Assert.That(credentials.Requests).IsEmpty();
        await Assert.That(requests).IsEmpty();
    }
    /// <summary>
    /// Still resolves the origin of a repository that is not disabled from the find alone, also when its code is refused.
    /// </summary>
    [Test]
    [Arguments("GitHub", GitHubOrigin, GitHubByName)]
    [Arguments("AzureDevOps", AdoOrigin, AdoByName)]
    public async Task ResolveOrigin_EnabledRepository_ResolvesFromTheFindAlone(string provider, string origin, string address,
        CancellationToken cancellationToken)
    {
        // Arrange
        (WorkspaceProviderConnection connection, string id) = Target(provider);
        var requests = new List<(string Address, string? Authorization)>();
        RecordingCredentialSource credentials = Recording(provider);
        using HostedTestServices services = RefusingCode(provider, isDisabled: false, credentials, requests);

        // Act
        HostedRemoteIdentity? identity = await services.Reader.ResolveOriginAsync(connection, origin, cancellationToken);

        // Assert
        await Assert.That((identity?.Identity.NativeRepositoryId, identity?.Locator, identity?.IsDisabled)).IsEqualTo((id, Locator(provider), false));
        await Assert.That(requests.Select(request => request.Address)).IsEquivalentTo(new[] { address }, CollectionOrdering.Matching);
        await Assert.That(credentials.Refusals).IsEmpty();
    }

    private static Task<ResolvedHostedRepository> ReadAsync(HostedTestServices services, WorkspaceProviderConnection connection, string read,
        string locator, string id, CancellationToken cancellationToken) => read switch
        {
            Listing => SingleAsync(services.Reader.ListAsync(connection, cancellationToken)),
            ByLocator => services.Reader.ResolveAsync(connection, locator, cancellationToken),
            ById => services.Reader.ResolveByIdAsync(connection, id, cancellationToken),
            _ => throw new ArgumentOutOfRangeException(nameof(read))
        };

    private static Task ReadCodeAsync(IWorkspaceHostedRepositories reader, WorkspaceProviderConnection connection,
        ResolvedHostedRepository repository, string read, CancellationToken cancellationToken) => read switch
        {
            "branches" => reader.ListBranchesAsync(connection, repository, cancellationToken),
            "head" => reader.ReadHeadAsync(connection, repository, "refs/heads/main", cancellationToken),
            "tree" => reader.ReadTreeAsync(connection, repository, Commit, new HostedTreeRequest("", true, 1024), cancellationToken),
            "files" => reader.ReadFilesAsync(connection, repository, Commit, [new("README.md", 1024)], cancellationToken),
            "runs" => reader.ListRunsAsync(connection, repository, 1, cancellationToken),
            "run" => reader.ReadRunAsync(connection, repository, 7, cancellationToken),
            _ => throw new ArgumentOutOfRangeException(nameof(read))
        };

    private static async Task<ResolvedHostedRepository> SingleAsync(Task<ResolvedHostedRepository[]> listing) => (await listing).Single();

    private static (WorkspaceProviderConnection Connection, string Id) Target(string provider) =>
        provider == "GitHub" ? (s_gitHub, "42") : (s_ado, AdoId);

    private static string Locator(string provider) => provider == "GitHub" ? "Owner/ledger" : "Finance/Ledger";

    private static RecordingCredentialSource Recording(string provider) =>
        new(ProviderCredential.PersonalToken(provider, ProviderGrant.Workspace, Token));

    /// <summary>
    /// Answers a find with the repository and the read that proves code access with a 403, as a provider does for
    /// a disabled repository.
    /// </summary>
    private static HostedTestServices RefusingCode(string provider, bool isDisabled, IProviderCredentials credentials,
        List<(string Address, string? Authorization)> requests)
    {
        string flag = isDisabled ? "true" : "false";
        string repository = provider == "GitHub"
            ? GitHubRepository("", $"\"disabled\":{flag},")
            : AdoRepository("", $"\"isDisabled\":{flag},");
        return new(Handler(path => path is GitHubCodePath or AdoCodePath
            ? (HttpStatusCode.Forbidden, "{}")
            : (HttpStatusCode.OK, repository), requests), credentials);
    }

    /// <summary>
    /// Answers the listing with the repositories in an array, the read that proves code access with no branches,
    /// and every other request with the repository.
    /// </summary>
    private static HostedTestServices GitHub(string repositories, List<(string Address, string? Authorization)>? requests = null) =>
        Approved(path => path switch
        {
            "/user/repos" => (HttpStatusCode.OK, $"[{repositories}]"),
            GitHubCodePath => (HttpStatusCode.OK, "[]"),
            _ => (HttpStatusCode.OK, repositories)
        }, requests);

    /// <summary>
    /// Answers the listing with the repositories in their envelope, the read that proves code access with no
    /// references, and every other request with the repository.
    /// </summary>
    private static HostedTestServices AzureDevOps(string repositories, List<(string Address, string? Authorization)>? requests = null) =>
        Approved(path => path switch
        {
            "/approved/_apis/git/repositories" => (HttpStatusCode.OK, $$"""{"value":[{{repositories}}]}"""),
            AdoCodePath => (HttpStatusCode.OK, """{"value":[]}"""),
            _ => (HttpStatusCode.OK, repositories)
        }, requests);

    private static HostedTestServices Approved(Func<string, (HttpStatusCode Status, string Body)> respond,
        List<(string Address, string? Authorization)>? requests) =>
        new(Handler(respond, requests),
            new ProviderCredentials($"{s_workspace:D}=https://github.com,{s_workspace:D}=https://dev.azure.com/approved", _ => Token));

    private static DesignerProviderTests.CallbackHandler Handler(Func<string, (HttpStatusCode Status, string Body)> respond,
        List<(string Address, string? Authorization)>? requests) => new(request =>
        {
            requests?.Add((request.RequestUri!.AbsoluteUri, request.Headers.Authorization?.Parameter));
            (HttpStatusCode status, string body) = respond(request.RequestUri!.AbsolutePath);
            return new HttpResponseMessage(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
        });

    /// <summary>
    /// Writes a GitHub repository from raw members, each ending with a comma, so a test can leave one out or malform it.
    /// </summary>
    private static string GitHubRepository(string ownerMembers, string members, int id = 42, string name = "ledger") =>
        "{" + members + $"\"id\":{id},\"name\":\"{name}\"," + "\"owner\":{" + ownerMembers + "\"login\":\"Owner\"}}";

    /// <summary>
    /// Writes an Azure DevOps repository from raw members of its project and of its own, each ending with a comma.
    /// </summary>
    private static string AdoRepository(string projectMembers, string members, string id = AdoId, string name = "Ledger") =>
        "{" + members + "\"id\":\"" + id + "\",\"name\":\"" + name + "\",\"project\":{" + projectMembers + "\"name\":\"Finance\"}}";
}
