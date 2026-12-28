using Epic.Workspace;

namespace Epic.Infra.Git;

/// <summary>
/// Resolves local revisions consistently for comparisons and worktrees.
/// </summary>
internal static class GitRevision
{
    private const string RemoteRefPrefix = "refs/remotes/";
    private const string OriginPrefix = RemoteRefPrefix + "origin/";
    private const string LocalBranchPrefix = "refs/heads/";
    private static readonly HashSet<int> s_noMatch = [0, 1];
    private static readonly string[] s_fallbacks =
        [OriginPrefix + "main", LocalBranchPrefix + "main", OriginPrefix + "master", LocalBranchPrefix + "master"];

    /// <summary>
    /// Resolves a comparison base even when the checkout has no copy of its recorded default branch.
    /// </summary>
    internal static async Task<(string Name, string Commit)?> BaseAsync(GitCheckout checkout, CancellationToken cancellationToken) =>
        await ResolveBaseAsync(checkout, respectKnownDefault: false, cancellationToken).ConfigureAwait(false) is { Commit: { } commit } branch
            ? (branch.Name, commit)
            : null;

    /// <summary>
    /// Resolves the default branch for Main activity so another branch cannot appear as its history.
    /// </summary>
    internal static Task<(string Name, string? Commit, string Branch)?> DefaultBranchAsync(GitCheckout checkout, CancellationToken cancellationToken) =>
        ResolveBaseAsync(checkout, respectKnownDefault: true, cancellationToken);

    private static async Task<(string Name, string? Commit, string Branch)?> ResolveBaseAsync(GitCheckout checkout, bool respectKnownDefault,
        CancellationToken cancellationToken)
    {
        string? originHead = await ResolveAsync(checkout, ["symbolic-ref", "--quiet", OriginPrefix + "HEAD"], cancellationToken).ConfigureAwait(false);
        IEnumerable<string> candidates = s_fallbacks;
        if (originHead?.StartsWith(OriginPrefix, StringComparison.Ordinal) == true)
        {
            candidates = respectKnownDefault
                ? [originHead, LocalBranchPrefix + originHead[OriginPrefix.Length..]]
                : [originHead, .. s_fallbacks];
        }

        foreach (string reference in candidates)
        {
            string? commit = await CommitAsync(checkout, reference, cancellationToken).ConfigureAwait(false);
            if (commit is not null)
            {
                string name = reference.StartsWith(RemoteRefPrefix, StringComparison.Ordinal) ? reference[RemoteRefPrefix.Length..] : reference[LocalBranchPrefix.Length..];
                string branch = reference.StartsWith(OriginPrefix, StringComparison.Ordinal) ? reference[OriginPrefix.Length..] : name;
                return (name, commit, branch);
            }
        }

        // Keep the symbolic target so Main activity can explain a stale origin/HEAD after a rename.
        return respectKnownDefault && originHead?.StartsWith(OriginPrefix, StringComparison.Ordinal) == true
            ? (originHead[RemoteRefPrefix.Length..], null, originHead[OriginPrefix.Length..])
            : null;
    }

    /// <summary>
    /// Peels a local revision to its commit, or returns null when it cannot be resolved.
    /// </summary>
    internal static Task<string?> CommitAsync(GitCheckout checkout, string revision, CancellationToken cancellationToken) =>
        ResolveAsync(checkout, ["rev-parse", "--verify", "--quiet", "--end-of-options", revision + "^{commit}"], cancellationToken);

    /// <summary>
    /// Reads a bounded revision result and treats exit code 1 as an absent ref.
    /// </summary>
    internal static async Task<string?> ResolveAsync(GitCheckout checkout, string[] arguments, CancellationToken cancellationToken)
    {
        GitDiffResult result = await GitDiffCommand.RunAsync(checkout, arguments, 4096, s_noMatch, cancellationToken).ConfigureAwait(false);
        if (result.ExitCode == 1 && !result.Truncated)
        {
            return null;
        }

        if (result.ExitCode != 0 || result.Truncated)
        {
            throw new RepositoryChangesException("Git could not read the checkout history. Check that the registered checkout is accessible.");
        }

        return result.Output.TrimEnd('\r', '\n');
    }
}
