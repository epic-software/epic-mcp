using System.Net;
using System.Text;
using Epic.Testing;
using Epic.Workspace.Contracts;

namespace Epic.ContractTests;

/// <summary>
/// Verifies that a find on Azure DevOps refuses a project that begins with an underscore, which no project can, and
/// a locator that is not a project and a repository of one segment each, so that neither a locator nor an origin
/// steers a read to another route of the service.
/// </summary>
public sealed class HostedAzureDevOpsLocatorTests
{
    private const string Token = "workspace-fixture";
    private const string AdoId = "10000000-0000-0000-0000-000000000001";
    private const string ByName = "https://dev.azure.com/approved/Finance_Team/_apis/git/repositories/_Ledger?api-version=7.1&";
    private const string Code = "https://dev.azure.com/approved/_apis/git/repositories/" + AdoId + "/refs?api-version=7.1&$top=1";

    private static readonly WorkspaceProviderConnection s_connection = new(Guid.Parse("40000000-0000-0000-0000-000000000004"),
        Guid.Parse("20000000-0000-0000-0000-000000000002"), "AzureDevOps", new("https://dev.azure.com/approved"));

    /// <summary>
    /// Refuses the locator as an invalid request before a credential is asked for and before anything is sent.
    /// </summary>
    [Test]
    [Arguments("_apis/repo")]
    [Arguments("_git/repo")]
    [Arguments("_/repo")]
    public async Task Resolve_ProjectThatBeginsWithAnUnderscore_IsRefusedBeforeAnythingIsAsked(string locator, CancellationToken cancellationToken)
    {
        // Arrange
        var asked = new List<string>();
        var sent = new List<(string Address, string? Authorization)>();
        using HostedTestServices services = Services(asked, sent);

        // Act
        WorkspaceProviderException? failure = await Assert.That(() =>
            services.Reader.ResolveAsync(s_connection, locator, cancellationToken)).ThrowsExactly<WorkspaceProviderException>();

        // Assert
        await Assert.That(failure!.Failure).IsEqualTo(WorkspaceProviderFailure.InvalidRequest);
        await Assert.That(failure.Message).Contains("project/repository", StringComparison.Ordinal);
        await Assert.That(asked).IsEmpty();
        await Assert.That(sent).IsEmpty();
    }

    /// <summary>
    /// Refuses a locator whose repository would leave its segment of the route, one with too many parts and one
    /// that lacks a part, before a credential is asked for and before anything is sent.
    /// </summary>
    [Test]
    [Arguments("Finance/..")]
    [Arguments("Finance/a\\b")]
    [Arguments("a/b/c")]
    [Arguments("Finance/")]
    [Arguments("/Books")]
    public async Task Resolve_LocatorThatIsNotTwoSegments_IsRefusedBeforeAnythingIsAsked(string locator, CancellationToken cancellationToken)
    {
        // Arrange
        var asked = new List<string>();
        var sent = new List<(string Address, string? Authorization)>();
        using HostedTestServices services = Services(asked, sent);

        // Act
        WorkspaceProviderException? failure = await Assert.That(() =>
            services.Reader.ResolveAsync(s_connection, locator, cancellationToken)).ThrowsExactly<WorkspaceProviderException>();

        // Assert
        await Assert.That(failure!.Failure).IsEqualTo(WorkspaceProviderFailure.InvalidRequest);
        await Assert.That(failure.Message).Contains("project/repository", StringComparison.Ordinal);
        await Assert.That(asked).IsEmpty();
        await Assert.That(sent).IsEmpty();
    }

    /// <summary>
    /// Answers that the origin names no repository, on both hosts, over SSH and also when the underscore is escaped,
    /// before a credential is asked for and before anything is sent.
    /// </summary>
    [Test]
    [Arguments("https://dev.azure.com/approved/_apis/_git/repo")]
    [Arguments("https://dev.azure.com/approved/%5Fapis/_git/repo")]
    [Arguments("https://approved.visualstudio.com/_apis/_git/repo")]
    [Arguments("git@ssh.dev.azure.com:v3/approved/_apis/repo")]
    public async Task ResolveOrigin_ProjectThatBeginsWithAnUnderscore_NamesNoRepository(string origin, CancellationToken cancellationToken)
    {
        // Arrange
        var asked = new List<string>();
        var sent = new List<(string Address, string? Authorization)>();
        using HostedTestServices services = Services(asked, sent);

        // Act
        HostedRemoteIdentity? identity = await services.Reader.ResolveOriginAsync(s_connection, origin, cancellationToken);

        // Assert
        await Assert.That(identity).IsNull();
        await Assert.That(asked).IsEmpty();
        await Assert.That(sent).IsEmpty();
    }

    /// <summary>
    /// Finds a repository whose project has an underscore further on and whose own name begins with one.
    /// </summary>
    [Test]
    public async Task Resolve_UnderscoreElsewhereInTheLocator_IsRead(CancellationToken cancellationToken)
    {
        // Arrange
        var sent = new List<(string Address, string? Authorization)>();
        using HostedTestServices services = Services([], sent);

        // Act
        ResolvedHostedRepository repository = await services.Reader.ResolveAsync(s_connection, "Finance_Team/_Ledger", cancellationToken);

        // Assert
        string authorization = Convert.ToBase64String(Encoding.ASCII.GetBytes(":" + Token));
        await Assert.That(repository.Identity.NativeRepositoryId).IsEqualTo(AdoId);
        await Assert.That(repository.Locator).IsEqualTo("Finance_Team/_Ledger");
        await Assert.That(sent).IsEquivalentTo(new (string Address, string? Authorization)[] { (ByName, authorization), (Code, authorization) }, CollectionOrdering.Matching);
    }

    /// <summary>
    /// Finds the repository of an origin with an ordinary project, so a refused origin is refused for its project.
    /// </summary>
    [Test]
    public async Task ResolveOrigin_OrdinaryProject_IsRead(CancellationToken cancellationToken)
    {
        // Arrange
        var sent = new List<(string Address, string? Authorization)>();
        using HostedTestServices services = Services([], sent);

        // Act
        HostedRemoteIdentity? identity = await services.Reader.ResolveOriginAsync(s_connection,
            "https://dev.azure.com/approved/Finance_Team/_git/_Ledger", cancellationToken);

        // Assert
        string authorization = Convert.ToBase64String(Encoding.ASCII.GetBytes(":" + Token));
        await Assert.That(identity?.Identity.NativeRepositoryId).IsEqualTo(AdoId);
        await Assert.That(sent).IsEquivalentTo(new (string Address, string? Authorization)[] { (ByName, authorization) }, CollectionOrdering.Matching);
    }

    /// <summary>
    /// Serves one repository to every address and remembers what was asked of the credential source and what was sent.
    /// </summary>
    private static HostedTestServices Services(List<string> asked, List<(string Address, string? Authorization)> sent) =>
        new(new DesignerProviderTests.CallbackHandler(request =>
        {
            sent.Add((request.RequestUri!.AbsoluteUri, request.Headers.Authorization?.Parameter));
            return new(HttpStatusCode.OK)
            {
                Content = new StringContent(request.RequestUri.AbsolutePath.EndsWith("/refs", StringComparison.Ordinal)
                    ? """{"value":[]}"""
                    : $$$"""{"id":"{{{AdoId}}}","name":"_Ledger","project":{"name":"Finance_Team"}}""", Encoding.UTF8, "application/json")
            };
        }), new FixedProviderCredentials(() =>
        {
            asked.Add(Token);
            return Token;
        }));
}
