using Epic.Connectors.GitHub.PullRequests.Dtos;
using Epic.Connectors.GitHub.Transport;
using Epic.Reviews.Contracts.PullRequests;

namespace Epic.Connectors.GitHub.PullRequests;

/// <summary>
/// Combines classic protection and branch rules without treating missing required checks as passed.
/// </summary>
internal static class PullRequestPolicyMapping
{
    /// <summary>
    /// Preserves app-specific check requirements and the strictest observed approval count.
    /// </summary>
    internal static (PullRequestPolicyDto[] Policies, int? RequiredApprovals) Map(
        PullRequestReviewObservation observation,
        IReadOnlyList<BranchRuleDto> rules)
    {
        int? requiredApprovals = observation.Protection?.RequiresApprovingReviews == true
            ? observation.Protection.RequiredApprovingReviewCount
            : null;
        bool requiresResolution = observation.Protection?.RequiresConversationResolution == true;
        var requiredChecks = new HashSet<(string Context, long? AppId)>();

        if (observation.Protection?.RequiresStatusChecks == true)
        {
            foreach (string context in observation.Protection.RequiredStatusCheckContexts)
            {
                requiredChecks.Add((context, null));
            }
        }

        foreach (BranchRuleDto rule in rules)
        {
            if (rule.Type == "pull_request")
            {
                RuleParametersDto parameters = rule.Parameters ?? throw GitHubApiConnection.InvalidResponse();

                if (parameters.RequiredApprovingReviewCount is int count)
                {
                    requiredApprovals = Math.Max(requiredApprovals ?? 0, count);
                }

                requiresResolution |= parameters.RequiredReviewThreadResolution;
            }
            else if (rule.Type == "required_status_checks")
            {
                RequiredCheckDto[] checks = rule.Parameters?.RequiredStatusChecks
                    ?? throw GitHubApiConnection.InvalidResponse();

                foreach (RequiredCheckDto check in checks)
                {
                    requiredChecks.Add((check.Context, check.IntegrationId is > 0 ? check.IntegrationId : null));
                }
            }
        }

        var policies = observation.Checks
            .Select(check => new PullRequestPolicyDto(GetName(check), GetStatus(check), check.IsRequired))
            .ToList();

        foreach ((string context, long? appId) in requiredChecks)
        {
            bool hasRequiredCheck = observation.Checks.Any(check =>
                GetName(check) == context
                && check.IsRequired
                && (appId is null || check.CheckSuite?.App?.DatabaseId == appId));

            if (!hasRequiredCheck)
            {
                policies.Add(new PullRequestPolicyDto(context, "Pending", true));
            }
        }

        if (requiredApprovals > 0 || observation.Decision is not null)
        {
            string status = observation.Decision switch
            {
                "APPROVED" => "Approved",
                "CHANGES_REQUESTED" => "Rejected",
                _ => "Pending"
            };

            policies.Add(new PullRequestPolicyDto("Required approvals", status, true));
        }

        if (requiresResolution)
        {
            string status = observation.ActiveThreads == 0 ? "Approved" : "Pending";
            policies.Add(new PullRequestPolicyDto("Required conversation resolution", status, true));
        }

        return (policies.ToArray(), requiredApprovals);
    }

    private static string GetName(CheckDto check) =>
        check.Name ?? check.Context ?? throw GitHubApiConnection.InvalidResponse();

    private static string GetStatus(CheckDto check) => (check.Conclusion ?? check.State ?? check.Status) switch
    {
        "SUCCESS" or "NEUTRAL" or "SKIPPED" => "Approved",
        "FAILURE" or "ERROR" or "TIMED_OUT" or "CANCELLED" or "ACTION_REQUIRED" or "STALE" or "STARTUP_FAILURE" => "Rejected",
        "IN_PROGRESS" => "Running",
        _ => "Queued"
    };
}
