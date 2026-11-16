using Epic.Connectors.Ado.Transport;
using Microsoft.TeamFoundation.SourceControl.WebApi;
using Microsoft.VisualStudio.Services.Common;

namespace Epic.Connectors.Ado.PullRequests;

/// <summary>
/// Reads the files one iteration of a pull request changed, with their line counts where Azure DevOps has a
/// text diff.
/// </summary>
internal sealed class AdoFileChangeReader
{
    /// <summary>
    /// The number of files Azure DevOps accepts in one request for file diffs.
    /// </summary>
    private const int FileDiffBatchSize = 10;

    /// <summary>
    /// The code Azure DevOps puts in front of its message when a path does not exist at one of the commits.
    /// </summary>
    private const string MissingItemCode = "VS403420:";

    private readonly AdoPullRequestScope _scope;

    /// <summary>
    /// Creates the reader for one admitted pull request.
    /// </summary>
    internal AdoFileChangeReader(AdoPullRequestScope scope) => _scope = scope;

    /// <summary>
    /// Reads the changed files of one iteration against the target branch.
    /// </summary>
    /// <param name="iteration">The iteration, which pins the file list and the text diffs to one revision.</param>
    /// <returns>
    /// The changed files in the order Azure DevOps lists them. A file has no line counts when the iteration
    /// lacks its commits or Azure DevOps has no text diff for the file.
    /// </returns>
    /// <exception cref="Epic.Reviews.Contracts.PullRequests.PullRequestAccessException">An answer is malformed.</exception>
    internal async Task<IReadOnlyList<AdoFileChange>> ReadAsync(GitPullRequestIteration iteration)
    {
        int iterationId = iteration.Id ?? throw AdoFailure.InvalidResponse();
        var changes = new List<AdoFileChange>();
        await foreach (GitPullRequestChange change in _scope.ReadIterationChangesAsync(iterationId).ConfigureAwait(false))
        {
            if (change.Item is not { IsFolder: false } item)
            {
                continue;
            }

            // Azure DevOps can omit the current path for a deleted file.
            string? path = string.IsNullOrEmpty(item.Path) ? change.OriginalPath : item.Path;
            if (!string.IsNullOrEmpty(path))
            {
                changes.Add(new AdoFileChange(path, change.ChangeType.ToString(), change.OriginalPath));
            }
        }

        if (iteration.CommonRefCommit?.CommitId is not { } baseCommit || iteration.SourceRefCommit?.CommitId is not { } sourceCommit)
        {
            return changes;
        }

        var diffs = new Dictionary<string, FileDiff>(StringComparer.Ordinal);
        foreach (AdoFileChange[] batch in changes.Chunk(FileDiffBatchSize))
        {
            await CollectDiffsAsync(batch, baseCommit, sourceCommit, diffs).ConfigureAwait(false);
        }

        return changes
            .Select(change => diffs.TryGetValue(change.Path, out FileDiff? diff) && diff.LineDiffBlocks is not null
                ? WithLineCounts(change, diff.LineDiffBlocks)
                : change)
            .ToArray();
    }

    private async Task CollectDiffsAsync(
        AdoFileChange[] batch, string baseCommit, string sourceCommit, Dictionary<string, FileDiff> diffs)
    {
        var criteria = new FileDiffsCriteria
        {
            BaseVersionCommit = baseCommit,
            TargetVersionCommit = sourceCommit,
            FileDiffParams = batch.Select(change => new FileDiffParams { Path = change.Path, OriginalPath = change.OriginalPath ?? change.Path })
        };
        try
        {
            List<FileDiff> answer = await _scope.Git.GetFileDiffsAsync(
                criteria, _scope.Project, _scope.Repository, cancellationToken: _scope.CancellationToken).ConfigureAwait(false);
            if (answer is null || answer.Any(diff => diff is null))
            {
                throw AdoFailure.InvalidResponse();
            }

            foreach (FileDiff diff in answer)
            {
                if ((diff.Path ?? diff.OriginalPath) is { } path)
                {
                    diffs[path] = diff;
                }
            }
        }
        catch (VssServiceException error) when (error.Message.StartsWith(MissingItemCode, StringComparison.Ordinal))
        {
            // Azure DevOps rejects the whole batch when one path is unavailable at the requested commits.
            if (batch.Length > 1)
            {
                foreach (AdoFileChange change in batch)
                {
                    await CollectDiffsAsync([change], baseCommit, sourceCommit, diffs).ConfigureAwait(false);
                }
            }
        }
    }

    /// <summary>
    /// Counts replaced lines once and keeps unmatched insertions and deletions separate.
    /// </summary>
    private static AdoFileChange WithLineCounts(AdoFileChange change, IEnumerable<LineDiffBlock> blocks)
    {
        int added = 0;
        int modified = 0;
        int removed = 0;
        foreach (LineDiffBlock block in blocks)
        {
            if (block.ChangeType == LineDiffBlockChangeType.Add)
            {
                added += block.ModifiedLinesCount;
            }
            else if (block.ChangeType == LineDiffBlockChangeType.Delete)
            {
                removed += block.OriginalLinesCount;
            }
            else if (block.ChangeType == LineDiffBlockChangeType.Edit)
            {
                int replaced = Math.Min(block.OriginalLinesCount, block.ModifiedLinesCount);
                modified += replaced;
                added += block.ModifiedLinesCount - replaced;
                removed += block.OriginalLinesCount - replaced;
            }
        }

        return change with { AddedLines = added, ModifiedLines = modified, RemovedLines = removed };
    }
}
