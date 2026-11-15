using Epic.Connectors.GitHub.PullRequests.Dtos;
using Epic.Connectors.GitHub.Transport;
using Epic.Reviews.Contracts.PullRequests;
using static Epic.Connectors.GitHub.PullRequests.ConnectorLabels;
using static Epic.Connectors.GitHub.PullRequests.GitHubVocabulary;

namespace Epic.Connectors.GitHub.PullRequests;

/// <summary>
/// Presents checks and branch requirements as the policies Reviews shows, without treating a missing required
/// check as passed.
/// </summary>
internal static class PullRequestPolicyMapping
{
    /// <summary>
    /// Lists every observed check, then every required check that nothing reported yet, then the two review
    /// requirements.
    /// </summary>
    internal static PullRequestPolicyDto[] Map(PullRequestReviewObservation observation, BranchRequirements requirements)
    {
        var policies = observation.Checks
            .Select(check => new PullRequestPolicyDto(GetName(check), MapStatus(check), check.IsRequired))
            .ToList();

        foreach (RequiredCheck required in requirements.RequiredChecks)
        {
            if (!IsReported(observation.Checks, required))
            {
                policies.Add(new PullRequestPolicyDto(required.Context, PolicyStatuses.Pending, IsBlocking: true));
            }
        }

        if (requirements.RequiredApprovals > 0 || observation.Decision is not null)
        {
            policies.Add(new PullRequestPolicyDto(PolicyName.RequiredApprovals, MapDecision(observation.Decision), IsBlocking: true));
        }

        if (requirements.RequiresConversationResolution)
        {
            string status = observation.ActiveThreads == 0 ? PolicyStatuses.Approved : PolicyStatuses.Pending;
            policies.Add(new PullRequestPolicyDto(PolicyName.RequiredConversationResolution, status, IsBlocking: true));
        }

        return [.. policies];
    }

    /// <summary>
    /// A required check counts as reported only by a check that GitHub itself marks as required, and by the app
    /// the requirement names. An optional check of the same name does not satisfy it.
    /// </summary>
    private static bool IsReported(IReadOnlyList<CheckDto> checks, RequiredCheck required) => checks.Any(check =>
        GetName(check) == required.Context
        && check.IsRequired
        && (required.AppId is null || check.CheckSuite?.App?.DatabaseId == required.AppId));

    private static string GetName(CheckDto check) =>
        check.Name ?? check.Context ?? throw GitHubFailure.InvalidResponse();

    private static string MapStatus(CheckDto check) => (check.Conclusion ?? check.State ?? check.Status) switch
    {
        CheckState.Success or CheckState.Neutral or CheckState.Skipped => PolicyStatuses.Approved,
        CheckState.Failure or CheckState.Error or CheckState.TimedOut or CheckState.Cancelled
            or CheckState.ActionRequired or CheckState.Stale or CheckState.StartupFailure => PolicyStatuses.Rejected,
        CheckState.InProgress => PolicyStatuses.Running,
        _ => PolicyStatuses.Queued
    };

    private static string MapDecision(string? decision) => decision switch
    {
        ReviewDecision.Approved => PolicyStatuses.Approved,
        ReviewDecision.ChangesRequested => PolicyStatuses.Rejected,
        _ => PolicyStatuses.Pending
    };
}
