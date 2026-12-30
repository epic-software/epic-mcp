using System.Net;
using System.Text;
using Epic.Testing;
using Epic.Workspace.Contracts;

namespace Epic.ContractTests;

/// <summary>
/// Verifies which origins of a checkout an Azure DevOps connection resolves: the clone addresses of both hosts over
/// HTTPS, also with a user name, and both SSH forms when they name the organization of the connection, and none that
/// names another organization.
/// </summary>
public sealed class HostedAzureDevOpsOriginTests
{
    private const string AdoId = "10000000-0000-0000-0000-000000000001";

    private static readonly WorkspaceProviderConnection s_connection = new(Guid.Parse("40000000-0000-0000-0000-000000000004"),
        Guid.Parse("20000000-0000-0000-0000-000000000002"), "AzureDevOps", new("https://dev.azure.com/approved"));

    /// <summary>
    /// Reads the repository that an origin names over HTTPS or SSH, at the organization address of the connection.
    /// The second address is the clone address that Azure DevOps itself shows, with the organization as user name.
    /// </summary>
    [Test]
    [Arguments("https://dev.azure.com/approved/Finance/_git/Books")]
    [Arguments("https://approved@dev.azure.com/approved/Finance/_git/Books")]
    [Arguments("https://approved.visualstudio.com/Finance/_git/Books")]
    [Arguments("git@ssh.dev.azure.com:v3/approved/Finance/Books")]
    [Arguments("ssh://git@ssh.dev.azure.com/v3/approved/Finance/Books")]
    public async Task ResolveOrigin_OriginInTheOrganizationOfTheConnection_IsReadAtThatOrganization(string origin,
        CancellationToken cancellationToken)
    {
        // Arrange
        var sent = new List<(string Address, string? Authorization)>();
        using HostedTestServices services = Services(sent);

        // Act
        HostedRemoteIdentity? identity = await services.Reader.ResolveOriginAsync(s_connection, origin, cancellationToken);

        // Assert
        await Assert.That(identity?.Identity.NativeRepositoryId).IsEqualTo(AdoId);
        await Assert.That(identity?.Locator).IsEqualTo("Finance/Books");
        await Assert.That(sent).IsEquivalentTo(new (string Address, string? Authorization)[]
        {
            // The parameter is the Base64 text of ":workspace-fixture".
            ("https://dev.azure.com/approved/Finance/_apis/git/repositories/Books?api-version=7.1&", "OndvcmtzcGFjZS1maXh0dXJl")
        }, CollectionOrdering.Matching);
    }

    /// <summary>
    /// Answers that an origin in another organization names no repository of the connection, over HTTPS on
    /// both hosts and in both SSH forms, and sends nothing.
    /// </summary>
    [Test]
    [Arguments("https://dev.azure.com/other/Finance/_git/Books")]
    [Arguments("https://other.visualstudio.com/Finance/_git/Books")]
    [Arguments("git@ssh.dev.azure.com:v3/other/Finance/Books")]
    [Arguments("ssh://git@ssh.dev.azure.com/v3/other/Finance/Books")]
    public async Task ResolveOrigin_OriginInAnotherOrganization_NamesNoRepositoryAndSendsNothing(string origin,
        CancellationToken cancellationToken)
    {
        // Arrange
        var sent = new List<(string Address, string? Authorization)>();
        using HostedTestServices services = Services(sent);

        // Act
        HostedRemoteIdentity? identity = await services.Reader.ResolveOriginAsync(s_connection, origin, cancellationToken);

        // Assert
        await Assert.That(identity).IsNull();
        await Assert.That(sent).IsEmpty();
    }

    /// <summary>
    /// Serves one repository to every address and remembers what was sent.
    /// </summary>
    private static HostedTestServices Services(List<(string Address, string? Authorization)> sent) =>
        new(new DesignerProviderTests.CallbackHandler(request =>
        {
            sent.Add((request.RequestUri!.AbsoluteUri, request.Headers.Authorization?.Parameter));
            return new(HttpStatusCode.OK)
            {
                Content = new StringContent($$$"""{"id":"{{{AdoId}}}","name":"Books","project":{"name":"Finance"}}""", Encoding.UTF8,
                    "application/json")
            };
        }), new FixedProviderCredentials(() => "workspace-fixture"));
}
