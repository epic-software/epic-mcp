using Epic.Reviews.Data.Sql.Rows;
using Epic.Reviews.Data.Sql.StoredFormats;
using Epic.Reviews.Domain;
using Epic.Reviews.Domain.PullRequests;

namespace Epic.Reviews.Data.Sql.RowMappers;

/// <summary>
/// Maps pull request observations to rows and rows back to validated observations.
/// </summary>
/// <remarks>
/// Reading goes through the validating constructor of the observation, so a row that breaks a rule is reported
/// as <see cref="InvalidDataException"/> and never becomes domain state. The functions hold no state and are
/// safe from any thread. <see cref="Apply"/> changes the row it is given.
/// </remarks>
internal static class PullRequestRowMapper
{
    /// <summary>
    /// Writes a first observation of a pull request as a row.
    /// </summary>
    /// <param name="pullRequest">The observation.</param>
    /// <param name="repositoryId">The stored identity of the catalog repository the observation is retained for.</param>
    /// <param name="pullRequestId">The local identity of the new row.</param>
    /// <returns>A new row.</returns>
    internal static PullRequestRow ToRow(PullRequest pullRequest, Guid repositoryId, Guid pullRequestId)
    {
        var row = new PullRequestRow
        {
            PullRequestId = pullRequestId,
            RepositoryId = repositoryId,
            ProviderPrKey = pullRequest.Reference,
            Provider = pullRequest.TargetRepository.Provider,
            ProviderOrganization = pullRequest.TargetRepository.Organization,
            NativeRepositoryId = pullRequest.TargetRepository.NativeRepositoryId,
            Number = pullRequest.Number,
            ObservedAtUtc = pullRequest.ObservedAtUtc.UtcDateTime
        };
        Apply(pullRequest, row);
        return row;
    }

    /// <summary>
    /// Copies the observed facts that a newer observation may change onto a row.
    /// </summary>
    /// <param name="pullRequest">The pull request after the observation was applied.</param>
    /// <param name="row">The row to update.</param>
    internal static void Apply(PullRequest pullRequest, PullRequestRow row)
    {
        row.ProviderOrganization = pullRequest.TargetRepository.Organization;
        row.ExternalReference = pullRequest.ExternalReference;
        row.SourceRepository = pullRequest.SourceRepository is { } source ? StoredDocuments.Write(source) : null;
        row.SourceRefName = pullRequest.SourceRefName;
        row.TargetRefName = pullRequest.TargetRefName;
        row.Title = pullRequest.Title;
        row.Status = pullRequest.Status;
        row.IsDraft = pullRequest.IsDraft;
        row.CreatedBy = pullRequest.CreatedBy;
        row.CreatedAtUtc = pullRequest.CreatedAtUtc?.UtcDateTime;
        row.ClosedAtUtc = pullRequest.ClosedAtUtc?.UtcDateTime;
        row.WebUrl = pullRequest.WebUrl?.AbsoluteUri;
        row.ObservedAtUtc = pullRequest.ObservedAtUtc.UtcDateTime;
    }

    /// <summary>
    /// Rebuilds a retained pull request observation.
    /// </summary>
    /// <param name="row">The stored row.</param>
    /// <param name="verifiedTarget">The current target when Workspace has verified a GitHub owner transfer.</param>
    /// <returns>The validated observation.</returns>
    /// <exception cref="InvalidDataException">The row breaks a rule of the observation.</exception>
    internal static PullRequest ToPullRequest(PullRequestRow row, PullRequestRepository? verifiedTarget = null)
    {
        try
        {
            return new PullRequest(
                targetRepository: verifiedTarget ?? new PullRequestRepository(row.Provider, row.ProviderOrganization, row.NativeRepositoryId),
                number: row.Number,
                externalReference: row.ExternalReference,
                sourceRepository: row.SourceRepository is null ? null : StoredDocuments.Read<PullRequestRepository>(row.SourceRepository),
                sourceRefName: row.SourceRefName,
                targetRefName: row.TargetRefName,
                title: row.Title,
                status: row.Status,
                isDraft: row.IsDraft,
                createdBy: row.CreatedBy,
                createdAtUtc: row.CreatedAtUtc,
                closedAtUtc: row.ClosedAtUtc,
                webUrl: row.WebUrl is null ? null : new Uri(row.WebUrl),
                observedAtUtc: row.ObservedAtUtc);
        }
        catch (Exception error) when (error is ReviewRuleException or ArgumentException or UriFormatException)
        {
            throw new InvalidDataException("Stored pull request breaks the rules of its observation.", error);
        }
    }
}
