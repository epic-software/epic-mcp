using Epic.Mcp;
using Epic.Reviews;
using Epic.Reviews.Contracts;
using Epic.Reviews.Contracts.PullRequests;

namespace Epic.Modules.Reviews;

/// <summary>
/// Names the capability actions the Reviews module declares and demands.
/// </summary>
internal static class ReviewsActions
{
    /// <summary>
    /// Local writes: registering Findings and Flags, retaining pull requests for review and deciding Flags.
    /// </summary>
    internal const string Register = "reviews.register";

    /// <summary>
    /// Reads one retained Finding, Flag or pull request.
    /// </summary>
    internal const string Read = "reviews.read";

    /// <summary>
    /// Lists and searches retained reviews.
    /// </summary>
    internal const string Query = "reviews.query";

    /// <summary>
    /// Publishes a Finding comment to the external provider; separate from <see cref="Register"/> so a caller
    /// allowed to register local Findings cannot write to Azure DevOps or GitHub. Tool-only: the HTTP shell
    /// dispatches no publish action.
    /// </summary>
    internal const string Publish = "reviews.publish";

    /// <summary>
    /// Workspace capability the app-hosted review tools also require; declared by the Workspace module.
    /// </summary>
    internal const string WorkspaceRead = "workspace.read";

    /// <summary>
    /// Workspace capability the app-hosted review tools also require; declared by the Workspace module.
    /// </summary>
    internal const string WorkspaceWrite = "workspace.write";
}

/// <summary>
/// Applies the Reviews module's one failure policy to every tool that returns a tool result.
/// </summary>
internal static class ReviewsToolEnvelope
{
    /// <summary>
    /// Shared envelope: provider, storage, lookup, conflict and argument faults reach the caller; everything else propagates.
    /// </summary>
    internal static ToolEnvelope Instance { get; } = new("Reviews access is not authorized.", error =>
        error is PullRequestAccessException or ReviewStorageException or FindingStorageException
            or FlagNotFoundException or FlagDecisionConflictException or ArgumentException);
}
