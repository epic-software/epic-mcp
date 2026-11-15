using System.Globalization;
using Epic.Connectors.Ado.Transport;
using Epic.Reviews.Contracts.PullRequests;
using Microsoft.TeamFoundation.Policy.WebApi;
using Newtonsoft.Json.Linq;

namespace Epic.Connectors.Ado.PullRequests;

/// <summary>
/// Reads the branch policies that Azure DevOps evaluated for one pull request.
/// </summary>
/// <remarks>
/// The policy client is resolved here, so an operation that needs no policies never asks for it.
/// </remarks>
internal sealed class AdoPullRequestPolicyReader
{
    private const string MinimumApproverCountSetting = "minimumApproverCount";
    private const string UnknownText = "Unknown";

    /// <summary>
    /// The id Azure DevOps gives the policy type "Minimum number of reviewers".
    /// </summary>
    private static readonly Guid s_minimumReviewersPolicy = new("fa4e907d-c16b-4a4c-9dfa-4906e5d171dd");

    private readonly IAdoConnection _connection;

    /// <summary>
    /// Creates the reader on the connection of one operation.
    /// </summary>
    internal AdoPullRequestPolicyReader(IAdoConnection connection) => _connection = connection;

    /// <summary>
    /// Reads the policy evaluations of one pull request.
    /// </summary>
    /// <param name="projectId">The id of the project the pull request belongs to.</param>
    /// <param name="pullRequestNumber">The number of the pull request.</param>
    /// <param name="cancellationToken">Cancels the read on behalf of the caller.</param>
    /// <returns>Every evaluation, and the strictest blocking minimum of approvals when there is one.</returns>
    /// <exception cref="PullRequestAccessException">The answer is malformed.</exception>
    internal async Task<AdoPolicyEvidence> ReadAsync(Guid projectId, int pullRequestNumber, CancellationToken cancellationToken)
    {
        PolicyHttpClient client = await _connection.GetClientAsync<PolicyHttpClient>(cancellationToken).ConfigureAwait(false);
        string artifactId = string.Create(
            CultureInfo.InvariantCulture, $"vstfs:///CodeReview/CodeReviewId/{projectId}/{pullRequestNumber}");
        List<PolicyEvaluationRecord> evaluations = await client.GetPolicyEvaluationsAsync(
            projectId, artifactId, cancellationToken: cancellationToken).ConfigureAwait(false);
        if (evaluations is null || evaluations.Any(evaluation => evaluation?.Configuration?.Type is null))
        {
            throw AdoFailure.InvalidResponse();
        }

        int? requiredApprovals = evaluations
            .Where(evaluation => evaluation.Configuration.Type.Id == s_minimumReviewersPolicy && evaluation.Configuration.IsBlocking)
            .Max(evaluation => ReadMinimumApproverCount(evaluation.Configuration));
        PullRequestPolicyDto[] policies = evaluations
            .Select(evaluation => new PullRequestPolicyDto(
                evaluation.Configuration.Type.DisplayName ?? UnknownText,
                evaluation.Status?.ToString() ?? UnknownText,
                evaluation.Configuration.IsBlocking))
            .ToArray();
        return new AdoPolicyEvidence(policies, requiredApprovals);
    }

    /// <summary>
    /// Reads the threshold of a minimum reviewers policy, and nothing when the setting is no whole number.
    /// </summary>
    private static int? ReadMinimumApproverCount(PolicyConfiguration configuration) =>
        configuration.Settings?[MinimumApproverCountSetting] is JValue { Type: JTokenType.Integer } count ? (int)count : null;
}
