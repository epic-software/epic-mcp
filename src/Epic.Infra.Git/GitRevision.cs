using Epic.Workspace;

namespace Epic.Infra.Git;

/// <summary>
/// Resolves local revisions consistently for comparisons and worktrees.
/// </summary>
internal static class GitRevision
{
    private static readonly HashSet<int> s_noMatch = [0, 1];
    private static readonly string[] s_fallbacks =
        ["refs/remotes/origin/main", "refs/heads/main", "refs/remotes/origin/master", "refs/heads/master"];

    /// <summary>
    /// Resolves the local origin default branch first, then the conventional main and master refs.
    /// </summary>
    internal static async Task<(string Name, string Commit)?> BaseAsync(GitCheckout checkout, CancellationToken cancellationToken)
    {
        string? originHead = await ResolveAsync(checkout, ["symbolic-ref", "--quiet", "refs/remotes/origin/HEAD"], cancellationToken).ConfigureAwait(false);
        IEnumerable<string> candidates = originHead?.StartsWith("refs/remotes/origin/", StringComparison.Ordinal) == true
            ? [originHead, .. s_fallbacks]
            : s_fallbacks;
        foreach (string reference in candidates)
        {
            string? commit = await CommitAsync(checkout, reference, cancellationToken).ConfigureAwait(false);
            if (commit is not null)
            {
                string name = reference.StartsWith("refs/remotes/", StringComparison.Ordinal) ? reference[13..] : reference[11..];
                return (name, commit);
            }
        }

        return null;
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
