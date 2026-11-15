using System.Globalization;
using Epic.Connectors.GitHub.PullRequests.Dtos;
using Epic.Connectors.GitHub.Transport;
using Epic.Reviews.Contracts.PullRequests;
using Epic.Reviews.Contracts.Repositories;
using Epic.Workspace.Contracts;

namespace Epic.Connectors.GitHub.PullRequests;

internal static class PullRequestMapping
{
    internal static PullRequestPreviewDto Preview(VerifiedPullRequest pullRequest, IReadOnlyList<ReviewDto> reviews, DateTimeOffset observedAt) =>
        new(Snapshot(pullRequest, observedAt), pullRequest.Source.Body, MergeStatus(pullRequest.Source), Reviewers(pullRequest.Source, reviews));

    internal static PullRequestSnapshotDto Snapshot(VerifiedPullRequest pullRequest, DateTimeOffset observedAt)
    {
        PullDto pull = pullRequest.Source;
        return new PullRequestSnapshotDto(
            TargetRepository: Repository(pullRequest.BaseRepository),
            Number: pullRequest.Number,
            ExternalReference: null,
            SourceRepository: pull.Head.Repo is null ? null : Repository(pull.Head.Repo),
            SourceRefName: "refs/heads/" + pull.Head.Ref,
            TargetRefName: "refs/heads/" + pullRequest.BaseBranch,
            Title: pull.Title,
            Status: pull.MergedAt is not null ? "Completed" : pull.State == "open" ? "Active" : "Abandoned",
            IsDraft: pull.Draft,
            CreatedBy: pull.User.Login,
            CreatedAtUtc: pull.CreatedAt,
            ClosedAtUtc: pull.ClosedAt,
            WebUrl: pull.HtmlUrl,
            ObservedAtUtc: observedAt);
    }

    internal static ProviderRepositoryDto Repository(RepositoryDto repository) => new(
        GitHubRepositoryAddress.ProviderName,
        GitHubRepositoryAddress.GetOrganizationUrl(repository.Owner.Login),
        repository.Id.ToString(CultureInfo.InvariantCulture));

    internal static string MergeStatus(PullDto pull) => pull.MergeableState switch
    {
        "clean" or "unstable" => "Succeeded",
        "dirty" => "Conflicts",
        "blocked" => "RejectedByPolicy",
        "behind" or "has_hooks" => "Queued",
        _ => "NotSet"
    };

    internal static PullRequestReviewerDto[] Reviewers(PullDto pull, IReadOnlyList<ReviewDto> reviews)
    {
        var votes = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (ReviewDto? review in reviews.Where(review => review.State != "PENDING").OrderBy(review => review.SubmittedAt).ThenBy(review => review.Id))
        {
            if (review.SubmittedAt is null)
            {
                throw GitHubApiConnection.InvalidResponse();
            }

            if (review.User is not { } user)
            {
                continue;
            }

            switch (review.State)
            {
                case "APPROVED": votes[user.Login] = 10; break;
                case "CHANGES_REQUESTED": votes[user.Login] = -5; break;
                case "DISMISSED": votes[user.Login] = 0; break;
                case "COMMENTED": votes.TryAdd(user.Login, 0); break;
            }
        }
        foreach (UserDto reviewer in pull.RequestedReviewers ?? [])
        {
            votes.TryAdd(reviewer.Login, 0);
        }

        foreach (TeamDto team in pull.RequestedTeams ?? [])
        {
            votes.TryAdd("team:" + team.Slug, 0);
        }

        return votes.Select(vote => new PullRequestReviewerDto(vote.Key, null, vote.Value)).ToArray();
    }

    internal static PullRequestChangeDto File(FileDto file)
    {
        var kind = file.Status switch { "added" => "Add", "removed" => "Delete", "renamed" => "Rename", "copied" => "Copy", _ => "Edit" };
        var change = new PullRequestChangeDto(file.Filename, kind, null, null, null, file.BlobUrl, file.PreviousFilename);
        if (file.Additions < 0 || file.Deletions < 0)
        {
            throw GitHubApiConnection.InvalidResponse();
        }

        if (file.Status == "added")
        {
            return change with { AddedLines = file.Additions, ModifiedLines = 0, RemovedLines = 0 };
        }

        if (file.Status == "removed")
        {
            return change with { AddedLines = 0, ModifiedLines = 0, RemovedLines = file.Deletions };
        }

        if (file.Patch is null)
        {
            return change;
        }

        var inserted = 0;
        var removed = 0;
        var modified = 0;
        var blockInserted = 0;
        var blockRemoved = 0;
        var inHunk = false;
        using var lines = new StringReader(file.Patch);
        while (lines.ReadLine() is { } line)
        {
            if (line.StartsWith("@@", StringComparison.Ordinal)) { Flush(); inHunk = true; }
            else if (inHunk && line.StartsWith('+'))
            {
                blockInserted++;
            }
            else if (inHunk && line.StartsWith('-'))
            {
                blockRemoved++;
            }
            else if (!line.StartsWith('\\'))
            {
                Flush();
            }
        }
        Flush();
        return inserted == file.Additions && removed == file.Deletions
            ? change with { AddedLines = inserted - modified, ModifiedLines = modified, RemovedLines = removed - modified }
            : change;

        void Flush()
        {
            inserted += blockInserted;
            removed += blockRemoved;
            modified += Math.Min(blockInserted, blockRemoved);
            blockInserted = blockRemoved = 0;
        }
    }
}
