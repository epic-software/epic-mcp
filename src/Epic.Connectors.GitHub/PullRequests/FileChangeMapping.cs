using Epic.Connectors.GitHub.PullRequests.Dtos;
using Epic.Connectors.GitHub.Transport;
using Epic.Reviews.Contracts.PullRequests;
using static Epic.Connectors.GitHub.PullRequests.ConnectorLabels;
using static Epic.Connectors.GitHub.PullRequests.GitHubVocabulary;

namespace Epic.Connectors.GitHub.PullRequests;

/// <summary>
/// Describes one changed file for Reviews, with line counts only where they are certain.
/// </summary>
internal static class FileChangeMapping
{
    /// <summary>
    /// Maps the status to a change type. A whole-file change takes its counts from the announced totals; any
    /// other change takes them from its patch, or has none.
    /// </summary>
    internal static PullRequestChangeDto Map(FileDto file)
    {
        if (file.Additions < 0 || file.Deletions < 0)
        {
            throw GitHubFailure.InvalidResponse();
        }

        var change = new PullRequestChangeDto(
            Path: file.Filename,
            ChangeType: MapChangeType(file.Status),
            AddedLines: null,
            ModifiedLines: null,
            RemovedLines: null,
            WebUrl: file.BlobUrl,
            OriginalPath: file.PreviousFilename);

        return file.Status switch
        {
            FileStatus.Added => change with { AddedLines = file.Additions, ModifiedLines = 0, RemovedLines = 0 },
            FileStatus.Removed => change with { AddedLines = 0, ModifiedLines = 0, RemovedLines = file.Deletions },
            _ => CountFromPatch(change, file)
        };
    }

    private static string MapChangeType(string status) => status switch
    {
        FileStatus.Added => ChangeTypes.Add,
        FileStatus.Removed => ChangeTypes.Delete,
        FileStatus.Renamed => ChangeTypes.Rename,
        FileStatus.Copied => ChangeTypes.Copy,
        _ => ChangeTypes.Edit
    };

    /// <summary>
    /// Leaves the counts out when the patch is missing, unreadable or does not add up to the announced totals:
    /// GitHub truncates large patches, and counts from a partial patch would mislead.
    /// </summary>
    private static PullRequestChangeDto CountFromPatch(PullRequestChangeDto change, FileDto file)
    {
        if (file.Patch is null
            || !UnifiedDiff.TryParse(file.Patch, out UnifiedDiff? diff)
            || diff.InsertedLines != file.Additions
            || diff.RemovedLines != file.Deletions)
        {
            return change;
        }

        return change with
        {
            AddedLines = diff.InsertedLines - diff.ReplacedLines,
            ModifiedLines = diff.ReplacedLines,
            RemovedLines = diff.RemovedLines - diff.ReplacedLines
        };
    }
}
