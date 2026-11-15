namespace Epic.Connectors.GitHub.PullRequests;

/// <summary>
/// Names the texts that only this connector writes into pull request views.
/// </summary>
/// <remarks>
/// The states, change types and votes that every connector shares are named in the Reviews contract.
/// </remarks>
internal static class ConnectorLabels
{
    internal const string BranchPrefix = "refs/heads/";
    internal const string TeamPrefix = "team:";
    internal const string UnknownAuthor = "Unknown";

    /// <summary>
    /// The policies GitHub has no name of its own for.
    /// </summary>
    internal static class PolicyName
    {
        internal const string RequiredApprovals = "Required approvals";
        internal const string RequiredConversationResolution = "Required conversation resolution";
        internal const string RepositoryRules = "Repository rules";
    }

    /// <summary>
    /// The reasons that go with a policy status.
    /// </summary>
    internal static class PolicyNote
    {
        internal const string UnavailableOnPlan = "Not available on this GitHub plan";
    }
}
