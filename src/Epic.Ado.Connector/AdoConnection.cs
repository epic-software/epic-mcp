using Epic.Ado.Connector.TestCases;
using Epic.Ado.Connector.Work;
using Microsoft.TeamFoundation.Policy.WebApi;
using Microsoft.TeamFoundation.SourceControl.WebApi;
using Microsoft.TeamFoundation.WorkItemTracking.WebApi;
using Microsoft.VisualStudio.Services.Common;
using Microsoft.VisualStudio.Services.WebApi;

namespace Epic.Ado.Connector;

/// <summary>
/// Holds one connection to an Azure DevOps organization, authenticated with a personal access token, and the services built on it.
/// </summary>
/// <remarks>
/// The token is sent with every request; a wrong or expired token surfaces as a VssUnauthorizedException on the first service call.
/// </remarks>
public sealed class AdoConnection : IDisposable
{
    private readonly VssConnection connection;

    private AdoConnection(VssConnection connection, GitHttpClient git, WorkItemTrackingHttpClient workItemTracking, PolicyHttpClient policy)
    {
        this.connection = connection;
        PullRequests = new PullRequestService(git, policy);
        Repositories = new RepositoryService(git);
        WorkItems = new WorkItemRetriever(workItemTracking);
        TestCases = new TestCaseRetriever(WorkItems);
    }

    /// <summary>
    /// Repositories of the organization.
    /// </summary>
    public IRepositoryService Repositories { get; }

    /// <summary>
    /// Pull requests of the organization.
    /// </summary>
    public IPullRequestService PullRequests { get; }

    /// <summary>
    /// Work items of the organization.
    /// </summary>
    public IWorkItemRetriever WorkItems { get; }

    /// <summary>
    /// Test cases of the organization.
    /// </summary>
    public ITestCaseRetriever TestCases { get; }

    /// <summary>
    /// Connects with a personal access token and resolves the service clients.
    /// </summary>
    /// <param name="organizationUrl">Organization URL, such as https://dev.azure.com/contoso.</param>
    /// <param name="personalAccessToken">Token with read access to code and work items.</param>
    /// <param name="cancellationToken">Cancels the client resolution.</param>
    /// <returns>The connection; dispose it when done.</returns>
    public static async Task<AdoConnection> ConnectAsync(Uri organizationUrl, string personalAccessToken, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(organizationUrl);
        ArgumentException.ThrowIfNullOrWhiteSpace(personalAccessToken);
        var connection = new VssConnection(organizationUrl, new VssBasicCredential(string.Empty, personalAccessToken));
        try
        {
            var git = await connection.GetClientAsync<GitHttpClient>(cancellationToken);
            var workItemTracking = await connection.GetClientAsync<WorkItemTrackingHttpClient>(cancellationToken);
            var policy = await connection.GetClientAsync<PolicyHttpClient>(cancellationToken);
            return new(connection, git, workItemTracking, policy);
        }
        catch
        {
            connection.Dispose();
            throw;
        }
    }

    /// <inheritdoc />
    public void Dispose() => connection.Dispose();
}
