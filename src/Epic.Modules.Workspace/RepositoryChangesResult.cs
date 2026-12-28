using System.ComponentModel;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Serialization;
using Epic.Mcp;
using Epic.Workspace;
using Epic.Workspace.Contracts;

namespace Epic.Modules.Workspace;

/// <summary>
/// Declares what repository_changes_list returns: the endpoints of one comparison and the files it changes.
/// </summary>
/// <param name="Branch">Checked-out branch.</param>
/// <param name="HeadCommit">Newer endpoint commit.</param>
/// <param name="BaseRef">Reference the base was taken from.</param>
/// <param name="BaseCommit">Older endpoint commit.</param>
/// <param name="Files">Changed files.</param>
/// <param name="Comparison">The comparison that was listed.</param>
/// <param name="Commit">The commit an againstCommit comparison used.</param>
internal sealed record RepositoryChangeListResult(
    [property: Description("Branch checked out in the repository; null when the checkout is detached.")] string? Branch,
    [property: Description("Full SHA of the newer endpoint; pass it as headCommit to repository_changes_patch. Null for a repository without commits.")] string? HeadCommit,
    [property: Description("Reference the base was taken from, for example main; null when the comparison has no base reference.")] string? BaseRef,
    [property: Description("Full SHA of the older endpoint; pass it as baseCommit to repository_changes_patch. Null for the working tree comparison.")] string? BaseCommit,
    [property: Description("Changed files, one entry per file and layer.")] IReadOnlyList<RepositoryChangedFileResult> Files,
    [property: Description("The comparison that was listed: workingTree, againstMain, previousCommit or againstCommit.")] string Comparison,
    [property: Description("The commit an againstCommit comparison used; null for the other comparisons.")] string? Commit)
{
    /// <summary>
    /// Projects a change list.
    /// </summary>
    /// <param name="list">The change list Git produced.</param>
    /// <returns>The change list as the Changes page reads it.</returns>
    internal static RepositoryChangeListResult From(RepositoryChangeList list) =>
        new(list.Branch, list.HeadCommit, list.BaseRef, list.BaseCommit,
            [.. list.Files.Select(file => new RepositoryChangedFileResult(file.Layer, file.Status, file.Path, file.OldPath))], list.Comparison, list.Commit);
}

/// <summary>
/// Describes one changed file within one change layer.
/// </summary>
/// <param name="Layer">Layer the change belongs to.</param>
/// <param name="Status">Git status letter.</param>
/// <param name="Path">Repository-relative path.</param>
/// <param name="OldPath">Path before a rename.</param>
internal sealed record RepositoryChangedFileResult(
    [property: Description("Layer of the change: committed, staged, unstaged or conflict. Pass it as layer to repository_changes_patch.")] string Layer,
    [property: Description("Git status of the change, for example M for modified, A for added, D for deleted, R for renamed or ? for untracked.")] string Status,
    [property: Description("Repository-relative path of the file, with / separators. Pass it as path to repository_changes_patch.")] string Path,
    [property: Description("Path of the file before a rename; null when the file was not renamed.")] string? OldPath);

/// <summary>
/// Declares what repository_changes_patch returns: one part of a file patch, or why there is no text patch.
/// </summary>
/// <param name="State">What the patch is.</param>
/// <param name="Text">The patch text of this part.</param>
/// <param name="Window">Where this part sits in the whole patch.</param>
/// <param name="PatchDigest">Identifies the complete patch across its windows.</param>
internal sealed record RepositoryPatchResult(
    [property: Description("text for a text patch; binary, conflict, tooLarge, empty or directory when there is no text patch to show.")] string State,
    [property: Description("Unified diff text of this part of the patch; null when state is not text.")] string? Text,
    [property: Description("Where this part sits in the whole patch and how to read the next part; null when state is not text.")] TextWindow? Window,
    [property: Description("Digest of the complete patch. Pass it as patchDigest to read another part; null when state is not text.")] string? PatchDigest)
{
    /// <summary>
    /// Projects one window of a patch, or the state of a patch without text.
    /// </summary>
    /// <param name="patch">The patch Git produced.</param>
    /// <param name="offset">Character position to start the window at.</param>
    /// <param name="limit">Most characters to return.</param>
    /// <param name="patchDigest">Digest received when the first part was read.</param>
    /// <returns>The part of the patch that was asked for.</returns>
    internal static RepositoryPatchResult From(RepositoryPatch patch, int offset, int limit, string? patchDigest)
    {
        string? actualDigest = patch.Text is null ? null : Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(patch.Text)));
        if (offset > 0 && patchDigest is null)
        {
            throw new RepositoryChangesException("Read the first part of the patch to get its digest before requesting a continuation.");
        }

        if (patchDigest is not null && !string.Equals(patchDigest, actualDigest, StringComparison.Ordinal))
        {
            throw new RepositoryChangesException("The file changed while its patch was read. Select the file again.");
        }

        if (patch.Text is null)
        {
            return new(patch.State, null, null, null);
        }

        var window = TextWindow.Read(patch.Text, offset, limit);
        return new(patch.State, window.Text, window, actualDigest);
    }
}

/// <summary>
/// Declares what repository_commits_list returns: local commits that match a query.
/// </summary>
/// <param name="Commits">Matching commits.</param>
internal sealed record RepositoryCommitsResult(
    [property: Description("Up to 40 locally available commits, an exact SHA match first, then message matches newest first.")] IReadOnlyList<RepositoryCommitResult> Commits)
{
    /// <summary>
    /// Projects the commits Git found.
    /// </summary>
    /// <param name="commits">The commits Git found.</param>
    /// <returns>The commits as the commit picker reads them.</returns>
    internal static RepositoryCommitsResult From(IEnumerable<RepositoryCommit> commits) =>
        new([.. commits.Select(commit => new RepositoryCommitResult(commit.Sha, commit.ShortSha, commit.Subject, commit.Author, commit.CommittedAt))]);
}

/// <summary>
/// Describes one local commit.
/// </summary>
/// <param name="Sha">Full SHA.</param>
/// <param name="ShortSha">Abbreviated SHA.</param>
/// <param name="Subject">First line of the message.</param>
/// <param name="Author">Author name.</param>
/// <param name="CommittedAt">Commit time.</param>
internal sealed record RepositoryCommitResult(
    [property: Description("Full SHA of the commit. Pass it as commit with comparison againstCommit.")] string Sha,
    [property: Description("Abbreviated SHA of the commit, for display.")] string ShortSha,
    [property: Description("First line of the commit message.")] string Subject,
    [property: Description("Name of the commit author.")] string Author,
    [property: Description("Commit time as an ISO 8601 date and time with offset.")] string CommittedAt);

/// <summary>
/// Keeps the default ref and the commit sequence together for Main activity.
/// </summary>
/// <param name="BaseRef">The selected default ref, or null when no default is known.</param>
/// <param name="Commits">Recent commits in first-parent order.</param>
internal sealed record RepositoryMainActivityResult(
    [property: Description("Selected default ref, including a known ref missing locally, or null when unknown.")] string? BaseRef,
    [property: Description("Up to 25 locally available first-parent commits.")] IReadOnlyList<RepositoryCommitResult> Commits)
{
    /// <summary>
    /// Shares the commit projection with the local commit picker.
    /// </summary>
    internal static RepositoryMainActivityResult From(RepositoryBranchHistory history) =>
        new(history.BaseRef, RepositoryCommitsResult.From(history.Commits).Commits);
}

/// <summary>
/// Carries hosted links independently of the local commit list.
/// </summary>
/// <param name="Links">Verified browser links keyed by full commit ID.</param>
/// <param name="Incomplete">Whether some provider checks could not finish.</param>
/// <param name="LocalOnly">Whether the checkout has no registered hosted repository.</param>
internal sealed record RepositoryMainActivityLinksResult(
    [property: Description("Verified browser links keyed by full commit ID.")] IReadOnlyDictionary<string, RepositoryActivityLink> Links,
    [property: Description("Whether some provider checks could not finish.")] bool Incomplete,
    [property: Description("Whether the checkout has no registered hosted repository.")] bool LocalOnly)
{
    /// <summary>
    /// Retains confirmed links alongside the availability of the read.
    /// </summary>
    internal static RepositoryMainActivityLinksResult From(RepositoryActivityLinksRead result) => new(result.Links, result.Incomplete, result.LocalOnly);
}

/// <summary>
/// Names the comparisons the Changes page offers; the wire names are the ones the page sends.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter<RepositoryComparison>))]
internal enum RepositoryComparison
{
    /// <summary>
    /// Staged, unstaged and conflicting changes in the checkout.
    /// </summary>
    [JsonStringEnumMemberName("workingTree")]
    WorkingTree,

    /// <summary>
    /// Commits since the merge base with main or master.
    /// </summary>
    [JsonStringEnumMemberName("againstMain")]
    AgainstMain,

    /// <summary>
    /// The last commit against its parent.
    /// </summary>
    [JsonStringEnumMemberName("previousCommit")]
    PreviousCommit,

    /// <summary>
    /// The checkout's head against a chosen commit.
    /// </summary>
    [JsonStringEnumMemberName("againstCommit")]
    AgainstCommit
}

/// <summary>
/// Names the layers a changed file can belong to; the wire names are lower case.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter<ChangeLayer>))]
internal enum ChangeLayer
{
    /// <summary>
    /// A change between two commits.
    /// </summary>
    [JsonStringEnumMemberName("committed")]
    Committed,

    /// <summary>
    /// A change in the index.
    /// </summary>
    [JsonStringEnumMemberName("staged")]
    Staged,

    /// <summary>
    /// A change in the working tree that is not staged.
    /// </summary>
    [JsonStringEnumMemberName("unstaged")]
    Unstaged,

    /// <summary>
    /// An unresolved merge conflict.
    /// </summary>
    [JsonStringEnumMemberName("conflict")]
    Conflict
}
