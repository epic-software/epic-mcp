using System.Net;
using System.Text;
using Epic.Workspace.Contracts;
using Epic.Workspace.Data.Providers;

namespace Epic.ContractTests;

/// <summary>
/// Verifies that every hosted read asks its credential source for the connection, the access and the
/// repositories of that read, and sends the credential that the source issued for it.
/// </summary>
public sealed class HostedCredentialRequestTests
{
    private const string Commit = "1111111111111111111111111111111111111111";
    private const string Tree = "2222222222222222222222222222222222222222";
    private const string Blob = "4444444444444444444444444444444444444444";
    private const string LastChange = "5555555555555555555555555555555555555555";
    private const string RefName = "refs/heads/main";
    private const string GitHubRepository = """{"id":42,"name":"ledger","owner":{"login":"Owner"}}""";
    private const string GitHubRun = $$$"""{"id":7,"run_attempt":1,"head_sha":"{{{Commit}}}","repository":{"id":42}}""";
    private const string AdoId = "10000000-0000-0000-0000-000000000001";
    private const string AdoRoot = "/approved/_apis/git/repositories/" + AdoId;
    private const string AdoRepository = $$$"""{"id":"{{{AdoId}}}","name":"Ledger","project":{"name":"Finance"}}""";

    /// <summary>
    /// Reads the repositories of an installation from its own route, page by page, with the issued token.
    /// </summary>
    [Test]
    [Property("Requirement", "provider-credential-grants")]
    public async Task GitHub_InstallationCredential_ListsAllPagesOfItsInstallation(CancellationToken cancellationToken)
    {
        WorkspaceProviderConnection connection = GitHubConnection();
        var source = new IssuingCredentials(_ => ProviderCredential.Installation("GitHub", "installation-fixture"));
        var requests = new List<(string Address, string? Authorization)>();
        using var services = new HostedTestServices(new DesignerProviderTests.CallbackHandler(request =>
        {
            string address = request.RequestUri!.AbsoluteUri;
            requests.Add((address, request.Headers.Authorization?.Parameter));
            IEnumerable<int> ids = address.EndsWith("page=1", StringComparison.Ordinal) ? Enumerable.Range(1, 100) : [101];
            return Json($$$"""{"total_count":101,"repositories":[{{{string.Join(',', ids.Select(Listed))}}}]}""");
        }), source);

        ResolvedHostedRepository[] repositories = await services.Reader.ListAsync(connection, cancellationToken);

        await Assert.That(repositories.Length).IsEqualTo(101);
        await Assert.That(repositories[^1]).IsEqualTo(new ResolvedHostedRepository(
            new("github", "https://github.com/owner", "101"), "Owner/repo-101", "repo-101", new("https://github.com/Owner/repo-101.git")));
        await Assert.That(requests).IsEquivalentTo(new (string, string?)[]
        {
            ("https://api.github.com/installation/repositories?per_page=100&page=1", "installation-fixture"),
            ("https://api.github.com/installation/repositories?per_page=100&page=2", "installation-fixture")
        }, CollectionOrdering.Matching);
        await Assert.That(source.Asked()).IsEquivalentTo(new[]
        {
            (connection.Id, ProviderAccessKind.Discover, ""),
            (connection.Id, ProviderAccessKind.Discover, "")
        }, CollectionOrdering.Matching);
    }

    /// <summary>
    /// Chooses the listing route from the kind of the credential that the read is sent with.
    /// </summary>
    [Test]
    [Property("Requirement", "provider-credential-grants")]
    [Arguments(true, "https://api.github.com/installation/repositories?per_page=100&page=1")]
    [Arguments(false, "https://api.github.com/user/repos?per_page=100&page=1")]
    public async Task GitHub_Listing_UsesTheRouteOfItsCredentialKind(bool installation, string expected, CancellationToken cancellationToken)
    {
        var source = new IssuingCredentials(_ => installation
            ? ProviderCredential.Installation("GitHub", "installation-fixture")
            : ProviderCredential.PersonalToken("GitHub", ProviderGrant.Workspace, "personal-fixture"));
        var requests = new List<(string Address, string? Authorization)>();
        using var services = new HostedTestServices(new DesignerProviderTests.CallbackHandler(request =>
        {
            requests.Add((request.RequestUri!.AbsoluteUri, request.Headers.Authorization?.Parameter));
            return RespondGitHub(request);
        }), source);

        ResolvedHostedRepository[] repositories = await services.Reader.ListAsync(GitHubConnection(), cancellationToken);

        await Assert.That(repositories.Select(repository => repository.Locator)).IsEquivalentTo(new[] { "Owner/ledger" });
        await Assert.That(requests).IsEquivalentTo(new (string, string?)[]
        {
            (expected, installation ? "installation-fixture" : "personal-fixture")
        }, CollectionOrdering.Matching);
    }

    /// <summary>
    /// Refuses a list whose pages would come from two different routes.
    /// </summary>
    [Test]
    [Property("Requirement", "provider-credential-grants")]
    public async Task GitHub_Listing_WhoseCredentialKindChangesBetweenPages_IsIncomplete(CancellationToken cancellationToken)
    {
        int issued = 0;
        var source = new IssuingCredentials(_ => issued++ == 0
            ? ProviderCredential.Installation("GitHub", "installation-fixture")
            : ProviderCredential.PersonalToken("GitHub", ProviderGrant.Workspace, "personal-fixture"));
        var requests = new List<string>();
        using var services = new HostedTestServices(new DesignerProviderTests.CallbackHandler(request =>
        {
            requests.Add(request.RequestUri!.AbsoluteUri);
            return Json($$$"""{"total_count":200,"repositories":[{{{string.Join(',', Enumerable.Range(1, 100).Select(Listed))}}}]}""");
        }), source);

        WorkspaceProviderException? failure = await Assert.That(() => services.Reader.ListAsync(GitHubConnection(), cancellationToken))
            .ThrowsExactly<WorkspaceProviderException>();

        await Assert.That(failure!.Failure).IsEqualTo(WorkspaceProviderFailure.Unavailable);
        await Assert.That(requests).IsEquivalentTo(new[] { "https://api.github.com/installation/repositories?per_page=100&page=1" });
    }

    /// <summary>
    /// Refuses a list of an installation that ends with fewer repositories than GitHub announced: on a short
    /// only page, and on a last page that repeats a repository of the page before.
    /// </summary>
    [Test]
    [Property("Requirement", "provider-credential-grants")]
    [Arguments(2, 3, 1)]
    [Arguments(100, 101, 2)]
    public async Task GitHub_InstallationListing_ThatEndsBelowItsAnnouncedCount_IsIncomplete(int firstPage, int announced, int pages,
        CancellationToken cancellationToken)
    {
        var source = new IssuingCredentials(_ => ProviderCredential.Installation("GitHub", "installation-fixture"));
        int sent = 0;
        using var services = new HostedTestServices(new DesignerProviderTests.CallbackHandler(request =>
        {
            sent++;
            IEnumerable<int> ids = request.RequestUri!.AbsoluteUri.EndsWith("page=1", StringComparison.Ordinal)
                ? Enumerable.Range(1, firstPage) : [firstPage];
            return Json($$$"""{"total_count":{{{announced}}},"repositories":[{{{string.Join(',', ids.Select(Listed))}}}]}""");
        }), source);

        WorkspaceProviderException? failure = await Assert.That(() => services.Reader.ListAsync(GitHubConnection(), cancellationToken))
            .ThrowsExactly<WorkspaceProviderException>();

        await Assert.That(failure!.Failure).IsEqualTo(WorkspaceProviderFailure.Unavailable);
        await Assert.That(sent).IsEqualTo(pages);
    }

    /// <summary>
    /// Refuses a list of an installation whose answer does not announce a usable count, because nothing then
    /// says that the list is complete.
    /// </summary>
    [Test]
    [Property("Requirement", "provider-credential-grants")]
    [Arguments("")]
    [Arguments("\"total_count\":\"1\",")]
    [Arguments("\"total_count\":-1,")]
    [Arguments("\"total_count\":1.5,")]
    public async Task GitHub_InstallationListing_WithoutAUsableCount_IsInvalid(string count, CancellationToken cancellationToken)
    {
        var source = new IssuingCredentials(_ => ProviderCredential.Installation("GitHub", "installation-fixture"));
        using var services = new HostedTestServices(new DesignerProviderTests.CallbackHandler(_ =>
            Json($$$"""{{{{count}}}"repositories":[{{{GitHubRepository}}}]}""")), source);

        WorkspaceProviderException? failure = await Assert.That(() => services.Reader.ListAsync(GitHubConnection(), cancellationToken))
            .ThrowsExactly<WorkspaceProviderException>();

        await Assert.That(failure!.Failure).IsEqualTo(WorkspaceProviderFailure.InvalidMetadata);
    }

    /// <summary>
    /// Sends each connection the credential that the host issued for it and no other.
    /// </summary>
    [Test]
    [Property("Requirement", "provider-credential-grants")]
    public async Task HostSource_IssuesACredentialPerConnection_AndEachReadSendsItsOwn(CancellationToken cancellationToken)
    {
        WorkspaceProviderConnection first = GitHubConnection();
        WorkspaceProviderConnection second = GitHubConnection();
        var source = new IssuingCredentials(request =>
            ProviderCredential.Installation("GitHub", request.Connection.Id == first.Id ? "installation-first" : "installation-second"));
        var requests = new List<(string Path, string? Authorization)>();
        using var services = new HostedTestServices(new DesignerProviderTests.CallbackHandler(request =>
        {
            requests.Add((request.RequestUri!.AbsolutePath, request.Headers.Authorization?.Parameter));
            return RespondGitHub(request);
        }), source);

        await services.Reader.ListAsync(first, cancellationToken);
        await services.Reader.ListAsync(second, cancellationToken);
        await services.Reader.ResolveByIdAsync(second, "42", cancellationToken);
        await services.Reader.ResolveByIdAsync(first, "42", cancellationToken);

        await Assert.That(requests).IsEquivalentTo(new (string, string?)[]
        {
            ("/installation/repositories", "installation-first"),
            ("/installation/repositories", "installation-second"),
            ("/repositories/42", "installation-second"),
            ("/repositories/42/branches", "installation-second"),
            ("/repositories/42", "installation-first"),
            ("/repositories/42/branches", "installation-first")
        }, CollectionOrdering.Matching);
    }

    /// <summary>
    /// Asks for discovery to find a repository and for code to read it, with the repository once it is known.
    /// </summary>
    [Test]
    [Property("Requirement", "provider-credential-grants")]
    public async Task GitHub_EachRead_AsksForItsAccessAndItsRepository(CancellationToken cancellationToken)
    {
        WorkspaceProviderConnection connection = GitHubConnection();
        var source = new IssuingCredentials(_ => ProviderCredential.Installation("GitHub", "installation-fixture"));
        using var services = new HostedTestServices(new DesignerProviderTests.CallbackHandler(RespondGitHub), source);
        HostedRepositoryReader reader = services.Reader;
        Guid id = connection.Id;

        await reader.ListAsync(connection, cancellationToken);
        await Assert.That(source.Take()).IsEquivalentTo(new[] { (id, ProviderAccessKind.Discover, "") }, CollectionOrdering.Matching);

        await reader.ResolveAsync(connection, "Owner/ledger", cancellationToken);
        await Assert.That(source.Take()).IsEquivalentTo(new[]
        {
            (id, ProviderAccessKind.Discover, ""),
            (id, ProviderAccessKind.Code, "42")
        }, CollectionOrdering.Matching);

        ResolvedHostedRepository repository = await reader.ResolveByIdAsync(connection, "42", cancellationToken);
        await Assert.That(source.Take()).IsEquivalentTo(new[]
        {
            (id, ProviderAccessKind.Discover, "42"),
            (id, ProviderAccessKind.Code, "42")
        }, CollectionOrdering.Matching);

        await reader.ResolveOriginAsync(connection, "https://github.com/Owner/ledger.git", cancellationToken);
        await Assert.That(source.Take()).IsEquivalentTo(new[] { (id, ProviderAccessKind.Discover, "") }, CollectionOrdering.Matching);

        await Assert.That(GitObjectId.TryParse(Commit, out GitObjectId? commit)).IsTrue();
        await reader.VerifyCommitAsync(connection, "42", commit!, cancellationToken);
        await Assert.That(source.Take()).IsEquivalentTo(new[] { (id, ProviderAccessKind.Code, "42") }, CollectionOrdering.Matching);

        await reader.ReadHeadAsync(connection, repository, RefName, cancellationToken);
        await Assert.That(source.Take()).IsEquivalentTo(new[] { (id, ProviderAccessKind.Code, "42") }, CollectionOrdering.Matching);

        HostedFile[] files = await reader.ReadFilesAsync(connection, repository, Commit, [new("README.md", 64)], cancellationToken);
        await Assert.That(files[0].LastChangedCommit).IsEqualTo(LastChange);
        await Assert.That(source.Take()).IsEquivalentTo(Enumerable.Repeat((id, ProviderAccessKind.Code, "42"), 4), CollectionOrdering.Matching);

        HostedBranch[] branches = await reader.ListBranchesAsync(connection, repository, cancellationToken);
        await Assert.That(branches).IsEmpty();
        await Assert.That(source.Take()).IsEquivalentTo(new[] { (id, ProviderAccessKind.Code, "42") }, CollectionOrdering.Matching);

        HostedTree tree = await reader.ReadTreeAsync(connection, repository, Commit, new("", Recursive: true, 1024), cancellationToken);
        await Assert.That(tree.Entries[0].Path).IsEqualTo("README.md");
        await Assert.That(source.Take()).IsEquivalentTo(Enumerable.Repeat((id, ProviderAccessKind.Code, "42"), 2), CollectionOrdering.Matching);

        HostedRunPage runs = await reader.ListRunsAsync(connection, repository, 1, cancellationToken);
        await Assert.That(runs.Runs[0].Id).IsEqualTo(7);
        await Assert.That(source.Take()).IsEquivalentTo(new[] { (id, ProviderAccessKind.Runs, "42") }, CollectionOrdering.Matching);

        HostedRunDetail run = await reader.ReadRunAsync(connection, repository, 7, cancellationToken);
        await Assert.That(run.Jobs).IsEmpty();
        await Assert.That(source.Take()).IsEquivalentTo(Enumerable.Repeat((id, ProviderAccessKind.Runs, "42"), 2), CollectionOrdering.Matching);
    }

    /// <summary>
    /// Asks the same of an Azure DevOps read, and for work items when it reads one.
    /// </summary>
    [Test]
    [Property("Requirement", "provider-credential-grants")]
    public async Task AzureDevOps_EachRead_AsksForItsAccessAndItsRepository(CancellationToken cancellationToken)
    {
        var connection = new WorkspaceProviderConnection(Guid.NewGuid(), Guid.NewGuid(), "AzureDevOps", new("https://dev.azure.com/approved"));
        var source = new IssuingCredentials(_ => ProviderCredential.PersonalToken("AzureDevOps", ProviderGrant.Workspace, "ado-fixture"));
        using var services = new HostedTestServices(new DesignerProviderTests.CallbackHandler(RespondAdo), source);
        HostedRepositoryReader reader = services.Reader;
        Guid id = connection.Id;

        await reader.ListAsync(connection, cancellationToken);
        await Assert.That(source.Take()).IsEquivalentTo(new[] { (id, ProviderAccessKind.Discover, "") }, CollectionOrdering.Matching);

        await reader.ResolveAsync(connection, "Finance/Ledger", cancellationToken);
        await Assert.That(source.Take()).IsEquivalentTo(new[]
        {
            (id, ProviderAccessKind.Discover, ""),
            (id, ProviderAccessKind.Code, AdoId)
        }, CollectionOrdering.Matching);

        ResolvedHostedRepository repository = await reader.ResolveByIdAsync(connection, AdoId, cancellationToken);
        await Assert.That(source.Take()).IsEquivalentTo(new[]
        {
            (id, ProviderAccessKind.Discover, AdoId),
            (id, ProviderAccessKind.Code, AdoId)
        }, CollectionOrdering.Matching);

        await Assert.That(GitObjectId.TryParse(Commit, out GitObjectId? commit)).IsTrue();
        await reader.VerifyCommitAsync(connection, AdoId, commit!, cancellationToken);
        await Assert.That(source.Take()).IsEquivalentTo(new[] { (id, ProviderAccessKind.Code, AdoId) }, CollectionOrdering.Matching);

        await reader.ReadHeadAsync(connection, repository, RefName, cancellationToken);
        await Assert.That(source.Take()).IsEquivalentTo(new[] { (id, ProviderAccessKind.Code, AdoId) }, CollectionOrdering.Matching);

        HostedFile[] files = await reader.ReadFilesAsync(connection, repository, Commit, [new("README.md", 64)], cancellationToken);
        await Assert.That(files[0].LastChangedCommit).IsEqualTo(LastChange);
        await Assert.That(source.Take()).IsEquivalentTo(Enumerable.Repeat((id, ProviderAccessKind.Code, AdoId), 3), CollectionOrdering.Matching);

        HostedBranch[] branches = await reader.ListBranchesAsync(connection, repository, cancellationToken);
        await Assert.That(branches[0].RefName).IsEqualTo(RefName);
        await Assert.That(source.Take()).IsEquivalentTo(new[] { (id, ProviderAccessKind.Code, AdoId) }, CollectionOrdering.Matching);

        HostedTree tree = await reader.ReadTreeAsync(connection, repository, Commit, new("", Recursive: true, 1024), cancellationToken);
        await Assert.That(tree.Entries[0].Path).IsEqualTo("README.md");
        await Assert.That(source.Take()).IsEquivalentTo(new[] { (id, ProviderAccessKind.Code, AdoId) }, CollectionOrdering.Matching);

        await new AdoWorkItemProvider(services.AdoHttp).ResolveAsync(connection, "7", cancellationToken);
        await Assert.That(source.Take()).IsEquivalentTo(new[] { (id, ProviderAccessKind.WorkItems, "") }, CollectionOrdering.Matching);
    }

    /// <summary>
    /// Tells the source once that the provider refused the token it issued, so it can drop a kept token.
    /// </summary>
    [Test]
    [Property("Requirement", "provider-credential-grants")]
    [Arguments(HttpStatusCode.Unauthorized)]
    [Arguments(HttpStatusCode.Forbidden)]
    public async Task RefusedCredential_IsReportedToItsSourceOnce(HttpStatusCode status, CancellationToken cancellationToken)
    {
        var issued = new List<ProviderCredential>();
        var source = new IssuingCredentials(_ =>
        {
            issued.Add(ProviderCredential.Installation("GitHub", "installation-fixture"));
            return issued[^1];
        });
        using var services = new HostedTestServices(new DesignerProviderTests.CallbackHandler(_ =>
            new HttpResponseMessage(status) { Content = new StringContent("{}") }), source);

        WorkspaceProviderException? failure = await Assert.That(() => services.Reader.ResolveByIdAsync(GitHubConnection(), "42", cancellationToken))
            .ThrowsExactly<WorkspaceProviderException>();

        await Assert.That(failure!.Failure).IsEqualTo(WorkspaceProviderFailure.Unavailable);
        await Assert.That(failure.ToString()).DoesNotContain("installation-fixture", StringComparison.Ordinal);
        await Assert.That(issued).HasSingleItem();
        await Assert.That(source.Refusals).HasSingleItem();
        await Assert.That(ReferenceEquals(source.Refusals[0], issued[0])).IsTrue();
    }

    /// <summary>
    /// Keeps a refusal of a public read and a throttled answer away from the source: no token was refused.
    /// </summary>
    [Test]
    [Property("Requirement", "provider-credential-grants")]
    [Arguments(true, HttpStatusCode.Unauthorized, null)]
    [Arguments(false, HttpStatusCode.Forbidden, "0")]
    [Arguments(false, HttpStatusCode.NotFound, null)]
    public async Task AnswerThatRefusesNoToken_IsNotReportedToTheSource(bool anonymous, HttpStatusCode status, string? remaining,
        CancellationToken cancellationToken)
    {
        var source = new IssuingCredentials(_ => anonymous
            ? ProviderCredential.Anonymous("GitHub")
            : ProviderCredential.Installation("GitHub", "installation-fixture"));
        using var services = new HostedTestServices(new DesignerProviderTests.CallbackHandler(_ =>
        {
            var response = new HttpResponseMessage(status) { Content = new StringContent("{}") };
            if (remaining is not null)
            {
                response.Headers.TryAddWithoutValidation("X-RateLimit-Remaining", remaining);
            }

            return response;
        }), source);

        await Assert.That(() => services.Reader.ResolveByIdAsync(GitHubConnection(), "42", cancellationToken))
            .ThrowsExactly<WorkspaceProviderException>();

        await Assert.That(source.Refusals).IsEmpty();
    }

    /// <summary>
    /// Fails the read with the report of a source that issues no credential, before anything is sent.
    /// </summary>
    [Test]
    [Property("Requirement", "provider-credential-grants")]
    [Arguments(WorkspaceProviderFailure.Unavailable)]
    [Arguments(WorkspaceProviderFailure.NotFound)]
    public async Task Source_ThatIssuesNoCredential_FailsTheReadWithoutSending(WorkspaceProviderFailure kind, CancellationToken cancellationToken)
    {
        const string message = "The connection has no installation to read with.";
        WorkspaceProviderException report = kind == WorkspaceProviderFailure.NotFound
            ? WorkspaceProviderException.NotFound(message)
            : WorkspaceProviderException.Unavailable(message);
        var source = new IssuingCredentials(_ => throw report);
        int sent = 0;
        using var services = new HostedTestServices(new DesignerProviderTests.CallbackHandler(request =>
        {
            sent++;
            return RespondGitHub(request);
        }), source);

        WorkspaceProviderException? failure = await Assert.That(() => services.Reader.ListAsync(GitHubConnection(), cancellationToken))
            .ThrowsExactly<WorkspaceProviderException>();

        await Assert.That(ReferenceEquals(failure, report)).IsTrue();
        await Assert.That(sent).IsEqualTo(0);
    }

    /// <summary>
    /// Fails an Azure Repos branch search with the report of a source that issues no credential for a later
    /// page. Only an answer of the provider is reported as a search that did not complete.
    /// </summary>
    [Test]
    [Property("Requirement", "provider-credential-grants")]
    public async Task Source_ThatIssuesNoCredentialForALaterPage_FailsTheSearchWithItsReport(CancellationToken cancellationToken)
    {
        var connection = new WorkspaceProviderConnection(Guid.NewGuid(), Guid.NewGuid(), "AzureDevOps", new("https://dev.azure.com/approved"));
        var report = WorkspaceProviderException.NotFound("The connection was removed from the workspace.");
        int searched = 0;
        var source = new IssuingCredentials(_ => searched == 0
            ? ProviderCredential.PersonalToken("AzureDevOps", ProviderGrant.Workspace, "ado-fixture")
            : throw report);
        using var services = new HostedTestServices(new DesignerProviderTests.CallbackHandler(request =>
        {
            if (!request.RequestUri!.Query.Contains("filter=", StringComparison.Ordinal))
            {
                return RespondAdo(request);
            }

            searched++;
            HttpResponseMessage page = Json("""{"value":[]}""");
            page.Headers.Add("x-ms-continuationtoken", "next");
            return page;
        }), source);
        ResolvedHostedRepository repository = await services.Reader.ResolveByIdAsync(connection, AdoId, cancellationToken);

        WorkspaceProviderException? failure = await Assert.That(() => services.Reader.ReadHeadAsync(connection, repository, RefName, cancellationToken))
            .ThrowsExactly<WorkspaceProviderException>();

        await Assert.That(ReferenceEquals(failure, report)).IsTrue();
        await Assert.That(searched).IsEqualTo(1);
    }

    /// <summary>
    /// Sends nothing with a credential that was issued for another provider than the connection.
    /// </summary>
    [Test]
    [Property("Requirement", "provider-credential-grants")]
    public async Task Credential_OfAnotherProvider_IsNeverSent(CancellationToken cancellationToken)
    {
        var source = new IssuingCredentials(_ => ProviderCredential.Installation("AzureDevOps", "installation-fixture"));
        int sent = 0;
        using var services = new HostedTestServices(new DesignerProviderTests.CallbackHandler(request =>
        {
            sent++;
            return RespondGitHub(request);
        }), source);

        WorkspaceProviderException? failure = await Assert.That(() => services.Reader.ListAsync(GitHubConnection(), cancellationToken))
            .ThrowsExactly<WorkspaceProviderException>();

        await Assert.That(failure!.Failure).IsEqualTo(WorkspaceProviderFailure.Unavailable);
        await Assert.That(sent).IsEqualTo(0);
    }

    /// <summary>
    /// Sends nothing with what a source that issues a credential per request returns from its synchronous
    /// member: a credential under the host grant without a token. A read that is handed it is unavailable.
    /// </summary>
    [Test]
    [Property("Requirement", "provider-credential-grants")]
    [Arguments("GitHub", "https://github.com")]
    [Arguments("AzureDevOps", "https://dev.azure.com/approved")]
    public async Task SynchronousAnswer_OfASourceThatIssuesPerRequest_IsNeverSent(string provider, string endpoint,
        CancellationToken cancellationToken)
    {
        var connection = new WorkspaceProviderConnection(Guid.NewGuid(), Guid.NewGuid(), provider, new(endpoint));
        int sent = 0;
        using var services = new HostedTestServices(new DesignerProviderTests.CallbackHandler(request =>
        {
            sent++;
            return provider == "GitHub" ? RespondGitHub(request) : RespondAdo(request);
        }), new SynchronousAnswersOfAPerRequestSource());

        WorkspaceProviderException? failure = await Assert.That(() => services.Reader.ListAsync(connection, cancellationToken))
            .ThrowsExactly<WorkspaceProviderException>();

        await Assert.That(failure!.Failure).IsEqualTo(WorkspaceProviderFailure.Unavailable);
        await Assert.That(sent).IsEqualTo(0);
    }

    private static WorkspaceProviderConnection GitHubConnection() =>
        new(Guid.NewGuid(), Guid.NewGuid(), "GitHub", new("https://github.com"));

    private static string Listed(int id) =>
        FormattableString.Invariant($$$"""{"id":{{{id}}},"name":"repo-{{{id}}}","owner":{"login":"Owner"}}""");

    private static HttpResponseMessage RespondGitHub(HttpRequestMessage request) => request.RequestUri!.AbsolutePath switch
    {
        "/user/repos" => Json($"[{GitHubRepository}]"),
        "/installation/repositories" => Json($$$"""{"total_count":1,"repositories":[{{{GitHubRepository}}}]}"""),
        "/repos/Owner/ledger" or "/repositories/42" => Json(GitHubRepository),
        "/repositories/42/branches" => Json("[]"),
        "/repositories/42/git/commits/" + Commit => Json($$$"""{"sha":"{{{Commit}}}","tree":{"sha":"{{{Tree}}}"}}"""),
        "/repositories/42/git/ref/heads/main" => Json($$$"""{"ref":"{{{RefName}}}","object":{"sha":"{{{Commit}}}"}}"""),
        "/repositories/42/git/trees/" + Tree =>
            Json($$$"""{"sha":"{{{Tree}}}","tree":[{"path":"README.md","type":"blob","mode":"100644","sha":"{{{Blob}}}"}]}"""),
        "/repositories/42/git/blobs/" + Blob => new(HttpStatusCode.OK) { Content = new ByteArrayContent("fixture"u8.ToArray()) },
        "/repositories/42/commits" => Json($$$"""[{"sha":"{{{LastChange}}}"}]"""),
        "/repositories/42/actions/runs" => Json($$"""{"total_count":1,"workflow_runs":[{{GitHubRun}}]}"""),
        "/repositories/42/actions/runs/7" => Json(GitHubRun),
        "/repositories/42/actions/runs/7/attempts/1/jobs" => Json("""{"total_count":0,"jobs":[]}"""),
        _ => new(HttpStatusCode.NotFound) { Content = new StringContent("{}") }
    };

    private static HttpResponseMessage RespondAdo(HttpRequestMessage request) => request.RequestUri!.AbsolutePath switch
    {
        "/approved/_apis/git/repositories" => Json($$$"""{"value":[{{{AdoRepository}}}]}"""),
        "/approved/Finance/_apis/git/repositories/Ledger" or AdoRoot => Json(AdoRepository),
        AdoRoot + "/refs" => Json($$$"""{"value":[{"name":"{{{RefName}}}","objectId":"{{{Commit}}}"}]}"""),
        AdoRoot + "/commits/" + Commit => Json($$$"""{"commitId":"{{{Commit}}}"}"""),
        AdoRoot + "/items" when request.RequestUri.Query.Contains("recursionLevel", StringComparison.Ordinal) => Json($$$"""
            {"value":[{"path":"/","gitObjectType":"tree","objectId":"{{{Tree}}}"},{"path":"/README.md","gitObjectType":"blob","objectId":"{{{Blob}}}"}]}
            """),
        AdoRoot + "/items" => Json($$$"""{"path":"/README.md","gitObjectType":"blob","objectId":"{{{Blob}}}","isSymLink":false}"""),
        AdoRoot + "/blobs/" + Blob => new(HttpStatusCode.OK) { Content = new ByteArrayContent("fixture"u8.ToArray()) },
        AdoRoot + "/commits" => Json($$$"""{"value":[{"commitId":"{{{LastChange}}}"}]}"""),
        "/approved/_apis/wit/workitems/7" => Json("""{"id":7,"fields":{"System.Title":"Close the ledger","System.TeamProject":"Finance"}}"""),
        _ => new(HttpStatusCode.NotFound) { Content = new StringContent("{}") }
    };

    private static HttpResponseMessage Json(string body) => new(HttpStatusCode.OK)
    {
        Content = new StringContent(body, Encoding.UTF8, "application/json")
    };

    /// <summary>
    /// Answers as the synchronous members of a host that issues a credential per request and has no token of
    /// its own. The asynchronous members keep their default, so a read is handed the synchronous answer.
    /// </summary>
    private sealed class SynchronousAnswersOfAPerRequestSource : IProviderCredentials
    {
        public ProviderCredential ForHost(string provider) => ProviderCredential.PersonalToken(provider, ProviderGrant.Host, null);

        public ProviderCredential ForConnection(WorkspaceProviderConnection connection) =>
            ProviderCredential.PersonalToken(connection.Provider, ProviderGrant.Host, null);

        public bool IsConfigured(string provider) => false;
    }

    /// <summary>
    /// Stands in for a host that issues a credential per request, after a wait, and remembers what it was asked.
    /// </summary>
    private sealed class IssuingCredentials(Func<ProviderCredentialRequest, ProviderCredential> issue) : IProviderCredentials
    {
        private readonly List<ProviderCredentialRequest> _requests = [];

        internal List<ProviderCredential> Refusals { get; } = [];

        public ProviderCredential ForHost(string provider) =>
            throw new InvalidOperationException("A hosted read never uses the host grant.");

        public ProviderCredential ForConnection(WorkspaceProviderConnection connection) =>
            throw new InvalidOperationException("A hosted read asks with its access and its repositories.");

        public bool IsConfigured(string provider) => false;

        public async ValueTask<ProviderCredential> ForConnectionAsync(ProviderCredentialRequest request, CancellationToken cancellationToken)
        {
            await Task.Yield();
            _requests.Add(request);
            return issue(request);
        }

        public void Refused(ProviderCredential credential) => Refusals.Add(credential);

        /// <summary>
        /// Reads what was asked so far: the connection, the access and the repository IDs joined by a comma.
        /// </summary>
        internal (Guid Connection, ProviderAccessKind Access, string Repositories)[] Asked() =>
            _requests.Select(request => (request.Connection.Id, request.Access, string.Join(',', request.NativeRepositoryIds))).ToArray();

        /// <summary>
        /// Reads what was asked since the last call and forgets it.
        /// </summary>
        internal (Guid Connection, ProviderAccessKind Access, string Repositories)[] Take()
        {
            (Guid, ProviderAccessKind, string)[] asked = Asked();
            _requests.Clear();
            return asked;
        }
    }
}
