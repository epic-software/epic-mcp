using Microsoft.TeamFoundation.Policy.WebApi;

namespace Epic.Connectors.Ado.PullRequests;

/// <summary>
/// Resolves the policy client only when detailed policy evidence is requested.
/// </summary>
internal sealed class AdoPullRequestPolicyReader(IAdoConnection connection) : IPullRequestPolicyReader
{
    private readonly IAdoConnection _connection = connection ?? throw new ArgumentNullException(nameof(connection));
    private const string MinimumApproverCountSetting = "minimumApproverCount";
    private static readonly Guid s_minimumReviewersPolicy = new("fa4e907d-c16b-4a4c-9dfa-4906e5d171dd");

    /// <inheritdoc />
    public async Task<PullRequestPolicies> ReadAsync(Guid projectId, int pullRequestNumber, CancellationToken cancellationToken)
    {
        PolicyHttpClient client = await _connection.GetClientAsync<PolicyHttpClient>(cancellationToken).ConfigureAwait(false);
        var artifactId = $"vstfs:///CodeReview/CodeReviewId/{projectId}/{pullRequestNumber}";
        List<PolicyEvaluationRecord> evaluations = await client.GetPolicyEvaluationsAsync(projectId, artifactId,
            cancellationToken: cancellationToken).ConfigureAwait(false);
        return Project(evaluations);
    }

    /// <summary>
    /// Keeps policy interpretation in the adapter that owns provider settings.
    /// </summary>
    internal static PullRequestPolicies Project(IEnumerable<PolicyEvaluationRecord> evaluations)
    {
        PolicyEvaluationRecord[] items = evaluations.ToArray();
        int? approvals = items.Where(evaluation => evaluation.Configuration.Type.Id == s_minimumReviewersPolicy
                && evaluation.Configuration.IsBlocking)
            .Max(evaluation => (int?)evaluation.Configuration.Settings[MinimumApproverCountSetting]);
        return new(items.Select(evaluation => new PullRequestPolicy(evaluation.Configuration.Type.DisplayName,
            evaluation.Status?.ToString() ?? "Unknown", evaluation.Configuration.IsBlocking)).ToArray(), approvals);
    }
}
