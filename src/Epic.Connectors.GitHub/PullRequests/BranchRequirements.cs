using Epic.Connectors.GitHub.PullRequests.Dtos;
using Epic.Connectors.GitHub.Transport;
using static Epic.Connectors.GitHub.PullRequests.GitHubVocabulary;

namespace Epic.Connectors.GitHub.PullRequests;

/// <summary>
/// A check that must pass before a merge, from any app or only when one app reports it.
/// </summary>
internal readonly record struct RequiredCheck(string Context, long? AppId);

/// <summary>
/// What the base branch demands before a merge, from classic branch protection and from rules together.
/// </summary>
internal sealed class BranchRequirements
{
    private BranchRequirements(int? requiredApprovals, bool requiresConversationResolution, IReadOnlyCollection<RequiredCheck> requiredChecks)
    {
        RequiredApprovals = requiredApprovals;
        RequiresConversationResolution = requiresConversationResolution;
        RequiredChecks = requiredChecks;
    }

    /// <summary>
    /// Gets the number of approvals that are required, or nothing when no source asks for approvals.
    /// </summary>
    internal int? RequiredApprovals { get; }

    internal bool RequiresConversationResolution { get; }

    internal IReadOnlyCollection<RequiredCheck> RequiredChecks { get; }

    /// <summary>
    /// Takes the strictest approval count and every required check of both sources.
    /// </summary>
    /// <remarks>
    /// Classic protection names a check by its context alone, so any app may report it. A rule may tie a check
    /// to one app.
    /// </remarks>
    internal static BranchRequirements Combine(ProtectionDto? protection, IReadOnlyList<BranchRuleDto> rules)
    {
        int? requiredApprovals = protection?.RequiresApprovingReviews == true
            ? protection.RequiredApprovingReviewCount
            : null;
        bool requiresResolution = protection?.RequiresConversationResolution == true;
        var requiredChecks = new HashSet<RequiredCheck>();

        if (protection?.RequiresStatusChecks == true)
        {
            foreach (string context in protection.RequiredStatusCheckContexts)
            {
                requiredChecks.Add(new RequiredCheck(context, AppId: null));
            }
        }

        foreach (BranchRuleDto rule in rules)
        {
            switch (rule.Type)
            {
                case RuleType.PullRequest:
                    RuleParametersDto parameters = rule.Parameters ?? throw GitHubFailure.InvalidResponse();

                    if (parameters.RequiredApprovingReviewCount is int count)
                    {
                        requiredApprovals = Math.Max(requiredApprovals ?? 0, count);
                    }

                    requiresResolution |= parameters.RequiredReviewThreadResolution;
                    break;

                case RuleType.RequiredStatusChecks:
                    RequiredCheckDto[] checks = rule.Parameters?.RequiredStatusChecks
                        ?? throw GitHubFailure.InvalidResponse();

                    foreach (RequiredCheckDto check in checks)
                    {
                        requiredChecks.Add(new RequiredCheck(check.Context, check.IntegrationId is > 0 ? check.IntegrationId : null));
                    }

                    break;
            }
        }

        return new BranchRequirements(requiredApprovals, requiresResolution, requiredChecks);
    }
}
