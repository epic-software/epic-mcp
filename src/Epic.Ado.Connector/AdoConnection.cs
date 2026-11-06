using System.Runtime.Loader;
using Epic.Ado.Connector.PullRequests;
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
        WorkItems = new WorkItemRetriever(workItemTracking);
        TestCases = new TestCaseRetriever(WorkItems);
        RelatedWorkItems = new RelatedWorkItemRetriever(WorkItems, TestCases);
    }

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
    /// Complete work item context for reports, including expanded test cases.
    /// </summary>
    public IRelatedWorkItemRetriever RelatedWorkItems { get; }

    /// <summary>
    /// Uses the token supplied to the MCP process so credentials stay outside stored settings.
    /// </summary>
    public static Task<AdoConnection> ConnectAsync(Uri organizationUrl, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(organizationUrl);
        var token = Environment.GetEnvironmentVariable("EPIC_ADO_PAT");
        if (string.IsNullOrWhiteSpace(token))
            throw new InvalidOperationException("Set EPIC_ADO_PAT in the MCP environment before connecting to Azure DevOps.");
        return ConnectAsync(organizationUrl, token, cancellationToken);
    }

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
        // The SDK resolves JSON type converters by name while discovering organization services.
        using var reflection = AssemblyLoadContext.EnterContextualReflection(typeof(AdoConnection).Assembly);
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
