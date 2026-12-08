using System.Net;
using System.Text;
using System.Text.Json;
using Epic.Workspace.Contracts;
using Epic.Workspace.Data.Providers;

namespace Epic.ContractTests;

/// <summary>
/// Verifies what each provider lists and where workspace credentials travel through in-memory HTTP endpoints.
/// </summary>
public sealed class HostedRepositoryListingTests
{
    /// <summary>
    /// Reads multiple GitHub pages with the registered workspace grant and derives clone addresses from admitted metadata.
    /// </summary>
    [Test]
    public async Task GitHub_ListsAllPages_AndUsesOnlyTheWorkspaceGrant(CancellationToken cancellationToken)
    {
        var workspace = Guid.NewGuid();
        var connection = new WorkspaceProviderConnection(Guid.NewGuid(), workspace, "GitHub", new("https://github.com"));
        var requests = new List<(string Address, string? Authorization)>();
        using var services = new HostedTestServices(new DesignerProviderTests.CallbackHandler(request =>
        {
            string address = request.RequestUri!.AbsoluteUri;
            string? authorization = request.Headers.Authorization?.Parameter;
            requests.Add((address, authorization));
            if (authorization is null)
            {
                return new HttpResponseMessage(HttpStatusCode.Unauthorized) { Content = new StringContent("{}") };
            }

            return Reply(address.EndsWith("page=1", StringComparison.Ordinal)
                ? Enumerable.Range(1, 100).Select(Repository).ToArray()
                : new[] { Repository(101) });
        }), new ProviderCredentials($"{workspace:D}=https://github.com", _ => "workspace-fixture"));

        ResolvedHostedRepository[] repositories = await services.Reader.ListAsync(connection, cancellationToken);
        WorkspaceProviderException? failure = await Assert.That(() =>
            services.Reader.ListAsync(connection with { WorkspaceId = Guid.NewGuid() }, cancellationToken))
            .ThrowsExactly<WorkspaceProviderException>();

        await Assert.That(repositories.Length).IsEqualTo(101);
        await Assert.That(repositories[^1]).IsEqualTo(new ResolvedHostedRepository(
            new("github", "https://github.com/owner", "101"), "Owner/repo-101", "repo-101", new("https://github.com/Owner/repo-101.git")));
        await Assert.That(failure!.Failure).IsEqualTo(WorkspaceProviderFailure.Unavailable);
        await Assert.That(requests).IsEquivalentTo(new (string, string?)[]
        {
            ("https://api.github.com/user/repos?per_page=100&page=1", "workspace-fixture"),
            ("https://api.github.com/user/repos?per_page=100&page=2", "workspace-fixture"),
            ("https://api.github.com/user/repos?per_page=100&page=1", null)
        }, CollectionOrdering.Matching);
    }

    /// <summary>
    /// Lists Azure DevOps repositories at organization scope and builds clone addresses from organization and project metadata.
    /// </summary>
    [Test]
    public async Task AzureDevOps_ListsAcrossProjects_AndKeepsTheAdmittedOrganization(CancellationToken cancellationToken)
    {
        var workspace = Guid.NewGuid();
        var connection = new WorkspaceProviderConnection(Guid.NewGuid(), workspace, "AzureDevOps", new("https://dev.azure.com/approved"));
        var requests = new List<(string Address, string? Scheme)>();
        using var services = new HostedTestServices(new DesignerProviderTests.CallbackHandler(request =>
        {
            requests.Add((request.RequestUri!.AbsoluteUri, request.Headers.Authorization?.Scheme));
            return Reply(new
            {
                value = new[]
                {
                    new { id = "3b04d08b-106c-4709-8c53-027b3d855b11", name = "Ledger", project = new { name = "Finance Team" }, remoteUrl = "https://example.test/other" },
                    new { id = "81ad98b8-1658-49c4-8e02-b5341808c640", name = "Stock", project = new { name = "Warehouse" }, remoteUrl = "https://example.test/other" }
                }
            });
        }), new ProviderCredentials($"{workspace:D}=https://dev.azure.com/approved", _ => "workspace-fixture"));

        ResolvedHostedRepository[] repositories = await services.Reader.ListAsync(connection, cancellationToken);

        await Assert.That(repositories.Select(repository => (repository.Locator, repository.CloneUrl.AbsoluteUri))).IsEquivalentTo(new[]
        {
            ("Finance Team/Ledger", "https://dev.azure.com/approved/Finance%20Team/_git/Ledger"),
            ("Warehouse/Stock", "https://dev.azure.com/approved/Warehouse/_git/Stock")
        }, CollectionOrdering.Matching);
        await Assert.That(requests).IsEquivalentTo(new[]
        {
            ("https://dev.azure.com/approved/_apis/git/repositories?api-version=7.1&includeHidden=false", (string?)"Basic")
        }, CollectionOrdering.Matching);
    }

    /// <summary>
    /// Routes a supported URL without a credential read or external request.
    /// </summary>
    [Test]
    [Arguments("https://github.com/GitOwner/Repo.git", "GitHub", "https://github.com/", "GitOwner/Repo")]
    [Arguments("https://example.visualstudio.com/Finance%20Team/_git/Ledger", "AzureDevOps", "https://dev.azure.com/example/", "Finance Team/Ledger")]
    public async Task ParseAddress_HostedRepository_ReturnsItsCanonicalEndpointAndLocator(string url, string provider, string serviceUrl, string locator)
    {
        using var services = new HostedTestServices(new DesignerProviderTests.CallbackHandler(_ =>
            Task.FromException<HttpResponseMessage>(new InvalidOperationException("URL parsing may not contact a provider."))),
            new ProviderCredentials(null, _ => throw new InvalidOperationException("URL parsing may not read a credential.")));

        HostedRepositoryAddress address = services.Reader.ParseAddress(new Uri(url));

        await Assert.That(address).IsEqualTo(new HostedRepositoryAddress(provider, new Uri(serviceUrl), locator));
    }

    /// <summary>
    /// Rejects repository addresses that could divert authentication or that do not name a supported HTTPS repository.
    /// </summary>
    [Test]
    [Arguments("https://github.com.example.test/Owner/Repo")]
    [Arguments("https://user:credential@github.com/Owner/Repo")]
    [Arguments("https://github.com/Owner/Repo?token=credential")]
    [Arguments("https://dev.azure.com/team/Project/_git/Repo#fragment")]
    [Arguments("https://dev.azure.com:8443/team/Project/_git/Repo")]
    [Arguments("https://dev.azure.com/team/Project/_git/Repo%2Fchild")]
    [Arguments("http://github.com/Owner/Repo")]
    public async Task ParseAddress_UnusableAddress_RefusesIt(string url)
    {
        using var services = new HostedTestServices(new DesignerProviderTests.CallbackHandler(_ =>
            Task.FromException<HttpResponseMessage>(new InvalidOperationException("A refused URL may not contact a provider."))),
            new ProviderCredentials(null, _ => throw new InvalidOperationException("A refused URL may not read a credential.")));

        WorkspaceProviderException? failure = await Assert.That(() => services.Reader.ParseAddress(new Uri(url)))
            .ThrowsExactly<WorkspaceProviderException>();

        await Assert.That(failure!.Failure).IsEqualTo(WorkspaceProviderFailure.InvalidRequest);
    }

    private static object Repository(int id) => new
    {
        id,
        name = FormattableString.Invariant($"repo-{id}"),
        owner = new { login = "Owner" },
        clone_url = "https://example.test/forged"
    };

    private static HttpResponseMessage Reply(object response) => new(HttpStatusCode.OK)
    {
        Content = new StringContent(JsonSerializer.Serialize(response), Encoding.UTF8, "application/json")
    };
}
