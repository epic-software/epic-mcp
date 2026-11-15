using Epic.Connectors.GitHub.PullRequests.Dtos;
using Epic.Connectors.GitHub.Transport;
using Epic.Reviews.Contracts.PullRequests;
using static Epic.Connectors.GitHub.PullRequests.ConnectorLabels;
using static Epic.Connectors.GitHub.PullRequests.GitHubVocabulary;

namespace Epic.Connectors.GitHub.PullRequests;

/// <summary>
/// Folds the reviews of a pull request into one vote per reviewer.
/// </summary>
internal static class ReviewerVotes
{
    /// <summary>
    /// Lets the latest approval, change request or dismissal of a reviewer decide. A comment never replaces an
    /// earlier decision. Requested reviewers and teams that have not reviewed yet appear without a vote.
    /// </summary>
    internal static PullRequestReviewerDto[] Fold(PullDto pullRequest, IReadOnlyList<ReviewDto> reviews)
    {
        var votes = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        IEnumerable<ReviewDto> submitted = reviews
            .Where(review => review.State != ReviewState.Pending)
            .OrderBy(review => review.SubmittedAt)
            .ThenBy(review => review.Id);

        foreach (ReviewDto review in submitted)
        {
            if (review.SubmittedAt is null)
            {
                throw GitHubFailure.InvalidResponse();
            }

            if (review.User is not { } user)
            {
                continue;
            }

            switch (review.State)
            {
                case ReviewState.Approved:
                    votes[user.Login] = ReviewVotes.Approved;
                    break;
                case ReviewState.ChangesRequested:
                    votes[user.Login] = ReviewVotes.WaitingForAuthor;
                    break;
                case ReviewState.Dismissed:
                    votes[user.Login] = ReviewVotes.None;
                    break;
                case ReviewState.Commented:
                    votes.TryAdd(user.Login, ReviewVotes.None);
                    break;
            }
        }

        foreach (UserDto reviewer in pullRequest.RequestedReviewers ?? [])
        {
            votes.TryAdd(reviewer.Login, ReviewVotes.None);
        }

        foreach (TeamDto team in pullRequest.RequestedTeams ?? [])
        {
            votes.TryAdd(TeamPrefix + team.Slug, ReviewVotes.None);
        }

        return votes
            .Select(vote => new PullRequestReviewerDto(DisplayName: vote.Key, IsRequired: null, Vote: vote.Value))
            .ToArray();
    }
}
