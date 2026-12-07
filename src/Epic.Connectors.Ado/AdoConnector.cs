using Epic.Connectors.Ado.Comments;
using Epic.Connectors.Ado.PullRequests;
using Epic.Connectors.Ado.Repositories;
using Epic.Connectors.Ado.Transport;
using Epic.Connectors.Ado.Work;
using Epic.Reviews.Contracts.Comments;
using Epic.Reviews.Contracts.PullRequests;
using Epic.Reviews.Contracts.Repositories;
using Epic.Workspace.Contracts;
using Epic.Workspace.Contracts.WorkItems;

namespace Epic.Connectors.Ado;

/// <summary>
/// Gives Reviews and Workspace their pull request, comment, repository and work item services for Azure DevOps
/// Services.
/// </summary>
/// <remarks>
/// This is the only place where the connector is put together: one session, shared by every service. A
/// connector holds no mutable state and is safe to use from any thread; create one and keep it.
/// </remarks>
public sealed class AdoConnector
{
    /// <summary>
    /// The name of the activity source that reports each Azure DevOps operation: its name, whether it writes,
    /// the failure kind, the status code and the type of the cause. It never reports an address, a body or a
    /// credential.
    /// </summary>
    public const string ActivitySourceName = AdoDiagnostics.SourceName;

    private AdoConnector(
        IPullRequestQueryService pullRequests,
        IPullRequestCommentService comments,
        IRepositoryService repositories,
        IWorkItemReportService workItems)
    {
        PullRequests = pullRequests;
        Comments = comments;
        Repositories = repositories;
        WorkItems = workItems;
    }

    /// <summary>
    /// Gets the service that lists and reads pull requests and their evidence.
    /// </summary>
    /// <value>Never <see langword="null"/>.</value>
    public IPullRequestQueryService PullRequests { get; }

    /// <summary>
    /// Gets the service that posts, answers, edits and deletes pull request comments.
    /// </summary>
    /// <value>Never <see langword="null"/>.</value>
    public IPullRequestCommentService Comments { get; }

    /// <summary>
    /// Gets the service that discovers the repositories of one project in the organization from Settings.
    /// </summary>
    /// <value>Never <see langword="null"/>.</value>
    public IRepositoryService Repositories { get; }

    /// <summary>
    /// Gets the service that reads one work item with its direct links as a Markdown report.
    /// </summary>
    /// <value>Never <see langword="null"/>.</value>
    public IWorkItemReportService WorkItems { get; }

    /// <summary>
    /// Composes provider services over the transport and credential policy supplied by Workspace.
    /// </summary>
    /// <param name="readConfiguredOrganization">Reads the organization from Settings after admission.</param>
    /// <param name="transport">Supplies the operation budget, SDK clients and raw REST sends.</param>
    /// <param name="credentials">Supplies the current host grant.</param>
    /// <param name="missingTokenMessage">Overrides the recovery text for a missing token.</param>
    /// <param name="clock">Supplies observation times.</param>
    /// <param name="createConnection">Supplies a substitute SDK connection for connector tests.</param>
    public static AdoConnector Create(
        Func<CancellationToken, ValueTask<Uri?>> readConfiguredOrganization,
        AdoTransport transport,
        IProviderCredentials credentials,
        string? missingTokenMessage = null,
        TimeProvider? clock = null,
        Func<Uri, string, IAdoConnection>? createConnection = null)
    {
        ArgumentNullException.ThrowIfNull(readConfiguredOrganization);
        ArgumentNullException.ThrowIfNull(transport);
        ArgumentNullException.ThrowIfNull(credentials);
        if (missingTokenMessage is not null)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(missingTokenMessage);
        }

        var session = new AdoSession(readConfiguredOrganization, transport, credentials, missingTokenMessage, createConnection);
        var access = new AdoPullRequestAccess(session);

        return new AdoConnector(
            new AdoPullRequestQueryService(access, clock ?? TimeProvider.System),
            new AdoPullRequestCommentService(access),
            new AdoRepositoryService(session),
            new AdoWorkItemReportService(session));
    }

    /// <summary>
    /// Tells whether a Git origin names a repository on Azure DevOps Services, without reading settings or
    /// credentials.
    /// </summary>
    /// <param name="origin">The Git origin of a checkout. May be <see langword="null"/> or empty.</param>
    /// <returns>
    /// <see langword="true"/> when the origin is an HTTPS or SSH address of a repository on
    /// <c>dev.azure.com</c> or a <c>visualstudio.com</c> organization; otherwise <see langword="false"/>.
    /// </returns>
    public static bool Supports(string? origin) => AdoRepositoryAddress.TryParse(origin, out _);
}
