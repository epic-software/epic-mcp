using System.Security.Cryptography;
using System.Text;

namespace Epic.Workspace;

/// <summary>
/// Reads locally registered worktrees and the Git facts used by the repository overview.
/// </summary>
public interface IRepositoryWorktreeReader
{
    /// <summary>
    /// Lists Git's current worktree registrations without inspecting their changes.
    /// </summary>
    Task<RepositoryWorktreeLocation[]> LocationsAsync(string checkout, CancellationToken cancellationToken);

    /// <summary>
    /// Reads the comparison and up to 50 worktrees, with an independent error for an unreadable worktree.
    /// </summary>
    Task<RepositoryWorktreeList> ListAsync(string checkout, CancellationToken cancellationToken,
        Func<RepositoryWorktreeLocation, bool>? inspect = null);

    /// <summary>
    /// Inspects the registered targets whose contents would be removed and records what would survive.
    /// </summary>
    Task<CheckoutDeletionInspection> InspectDeletionAsync(string checkout, IReadOnlyList<RepositoryWorktreeLocation> targets,
        bool removingRepository, CancellationToken cancellationToken);
}

/// <summary>
/// Identifies one Git-registered worktree without accepting a path from the caller.
/// </summary>
/// <param name="Id">Opaque identity suitable for a later lookup against Git's current list.</param>
/// <param name="Path">Local absolute path reported by Git, for server use.</param>
/// <param name="Branch">Local branch name, or null for a detached head.</param>
/// <param name="Missing">Whether Git's registered folder or marker is absent.</param>
public sealed record RepositoryWorktreeLocation(string Id, string Path, string? Branch, bool Missing)
{
    /// <summary>
    /// Indicates that Git considers the registration stale and it has no checkout marker.
    /// </summary>
    public bool CanForget { get; init; }

    /// <summary>
    /// Explains why a missing registration cannot be removed, when Git provided enough state to tell.
    /// </summary>
    public string? ForgetBlockedReason { get; init; }

    /// <summary>
    /// Finds a unique registration. Ambiguous selections are treated as unavailable.
    /// </summary>
    public static RepositoryWorktreeLocation? Resolve(IEnumerable<RepositoryWorktreeLocation> locations, string worktreeId)
    {
        RepositoryWorktreeLocation[] matches = locations.Where(location => location.Id == worktreeId).Take(2).ToArray();
        return matches is [var match] ? match : null;
    }

    /// <summary>
    /// Derives the opaque lookup key assigned to a Git registration at this path.
    /// </summary>
    public static string IdForPath(string path)
    {
        string normalized = System.IO.Path.TrimEndingDirectorySeparator(System.IO.Path.GetFullPath(path));
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(normalized)));
    }
}

/// <summary>
/// Reports a bounded snapshot of local worktrees and the comparison shared by their statistics.
/// </summary>
/// <param name="BaseRef">Local name of the remote default branch or fallback, if available.</param>
/// <param name="Truncated">Whether the repository has more than 50 worktrees.</param>
/// <param name="Worktrees">The registered main checkout first, then its linked worktrees.</param>
public sealed record RepositoryWorktreeList(string? BaseRef, bool Truncated, RepositoryWorktreeStatistics[] Worktrees);

/// <summary>
/// Reports one worktree's local state and comparison counts.
/// </summary>
/// <param name="Location">The location registered in Git.</param>
/// <param name="ChangedFiles">Number of tracked files that differ from the merge base.</param>
/// <param name="AddedLines">Number of text lines added since the merge base.</param>
/// <param name="DeletedLines">Number of text lines removed since the merge base.</param>
/// <param name="CommitsAhead">Number of commits reachable from this worktree but absent from the base.</param>
/// <param name="Uncommitted">Number of files with staged, unstaged or untracked changes.</param>
/// <param name="LastCommit">Committer timestamp in ISO 8601 format.</param>
/// <param name="Author">Author of the head commit.</param>
/// <param name="StatsError">User-safe reason when some counts are unavailable.</param>
public sealed record RepositoryWorktreeStatistics(RepositoryWorktreeLocation Location, int? ChangedFiles = null,
    int? AddedLines = null, int? DeletedLines = null, int? CommitsAhead = null, int? Uncommitted = null,
    string? LastCommit = null, string? Author = null, string? StatsError = null);
