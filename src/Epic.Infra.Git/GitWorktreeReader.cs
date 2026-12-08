using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Epic.Workspace;
using Epic.Workspace.Domain;

namespace Epic.Infra.Git;

/// <summary>
/// Reads a repository's Git-registered worktrees without writing to them or following remote refs over the network.
/// </summary>
public sealed partial class GitWorktreeReader : IRepositoryWorktreeReader
{
    private const int ListLimit = 1024 * 1024;
    private const int MaxWorktrees = 50;
    private static readonly Version s_minimumVersion = new(2, 41, 0);

    /// <summary>
    /// Lists current registrations for resolving an opaque worktree identity.
    /// </summary>
    public async Task<RepositoryWorktreeLocation[]> LocationsAsync(string checkout, CancellationToken cancellationToken)
    {
        GitCheckout main = await GitDiffCommand.OpenAsync(checkout, cancellationToken).ConfigureAwait(false);
        return await LocationsAsync(main, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Returns bounded statistics while allowing other rows to complete if one cannot be read.
    /// </summary>
    public async Task<RepositoryWorktreeList> ListAsync(string checkout, CancellationToken cancellationToken)
    {
        GitCheckout main = await GitDiffCommand.OpenAsync(checkout, cancellationToken).ConfigureAwait(false);
        RepositoryWorktreeLocation[] locations = await LocationsAsync(main, cancellationToken).ConfigureAwait(false);
        (string Name, string Commit)? baseRef = await GitRevision.BaseAsync(main, cancellationToken).ConfigureAwait(false);
        var results = new RepositoryWorktreeStatistics[Math.Min(locations.Length, MaxWorktrees)];
        var options = new ParallelOptions { MaxDegreeOfParallelism = 4, CancellationToken = cancellationToken };
        await Parallel.ForEachAsync(Enumerable.Range(0, results.Length), options, async (index, token) =>
        {
            results[index] = await ReadStatisticsAsync(main, locations[index], baseRef?.Commit, token).ConfigureAwait(false);
        }).ConfigureAwait(false);
        return new(baseRef?.Name, locations.Length > results.Length, results);
    }

    /// <summary>
    /// Detects local-only changes, including heads of detached worktrees and local branches.
    /// </summary>
    public async Task<string[]> LocalOnlyWorkAsync(string checkout, CancellationToken cancellationToken)
    {
        GitCheckout main = await GitDiffCommand.OpenAsync(checkout, cancellationToken).ConfigureAwait(false);
        var results = new List<string>();
        var heads = new List<string>();
        foreach (RepositoryWorktreeLocation location in await LocationsAsync(main, cancellationToken).ConfigureAwait(false))
        {
            if (location.Missing)
            {
                continue;
            }

            GitWorktreeTopology topology = await GitWorktreeTopology.OpenAsync(main, location.Path, cancellationToken).ConfigureAwait(false);
            GitCheckout tree = topology.Checkout;
            if (await GitRevision.CommitAsync(tree, "HEAD", cancellationToken).ConfigureAwait(false) is { } head)
            {
                heads.Add(head);
            }

            int changed = await ReadUncommittedAsync(tree, cancellationToken).ConfigureAwait(false);
            await topology.VerifyAsync(cancellationToken).ConfigureAwait(false);
            if (changed > 0)
            {
                results.Add($"{location.Branch ?? "Detached checkout"}: {changed} file(s) with uncommitted changes");
            }
        }

        string commits = await ReadAsync(main, ["rev-list", "--count", "--branches", "--tags", .. heads, "--not", "--remotes", "--"], cancellationToken)
            .ConfigureAwait(false);
        if (Number(commits.Trim()) > 0)
        {
            results.Add($"{commits.Trim()} commit(s) absent from remote-tracking branches");
        }

        string stashes = await ReadAsync(main, ["stash", "list", "--format=%H"], cancellationToken).ConfigureAwait(false);
        if (stashes.Length > 0)
        {
            results.Add($"{stashes.Count(character => character == '\n')} stash(es)");
        }

        return results.ToArray();
    }

    /// <summary>
    /// Accepts Git versions that support the worktree reader's required command options.
    /// </summary>
    internal static bool SupportsWorktrees(string versionOutput) =>
        Version.TryParse(GitVersion().Match(versionOutput).Value, out Version? installed) && installed >= s_minimumVersion;

    /// <summary>
    /// Resolves an opaque selection against the authorized checkout's current registrations.
    /// </summary>
    internal static async Task<GitWorktreeTopology> OpenForReadAsync(string checkout, string worktreeId, CancellationToken cancellationToken)
    {
        GitCheckout main = await GitDiffCommand.OpenAsync(checkout, cancellationToken).ConfigureAwait(false);
        RepositoryWorktreeLocation[] locations = await LocationsAsync(main, cancellationToken).ConfigureAwait(false);
        RepositoryWorktreeLocation location = locations.FirstOrDefault(entry => !entry.Missing && entry.Id == worktreeId)
            ?? throw new RepositoryChangesException("This worktree no longer exists. Refresh the list.");
        return await GitWorktreeTopology.OpenAsync(main, location.Path, cancellationToken).ConfigureAwait(false);
    }

    private static async Task<RepositoryWorktreeLocation[]> LocationsAsync(GitCheckout checkout, CancellationToken cancellationToken)
    {
        string version = await ReadAsync(checkout, ["version"], cancellationToken).ConfigureAwait(false);
        if (!SupportsWorktrees(version))
        {
            throw new RepositoryChangesException($"Worktree operations require Git {s_minimumVersion} or later.");
        }

        string listing = await ReadAsync(checkout, ["worktree", "list", "--porcelain", "-z"], cancellationToken).ConfigureAwait(false);
        string mainPath = Path.TrimEndingDirectorySeparator(Path.GetFullPath(checkout.Path));
        var worktrees = new List<RepositoryWorktreeLocation>();
        foreach (string entry in listing.Split("\0\0", StringSplitOptions.RemoveEmptyEntries))
        {
            string[] fields = entry.Split('\0');
            if (!fields[0].StartsWith("worktree ", StringComparison.Ordinal) || !CheckoutLocation.IsLocal(fields[0][9..])
                || !Path.IsPathFullyQualified(fields[0][9..]) || fields.Contains("bare", StringComparer.Ordinal))
            {
                continue;
            }

            string path = Path.TrimEndingDirectorySeparator(Path.GetFullPath(fields[0][9..]));
            string? branch = fields.FirstOrDefault(field => field.StartsWith("branch refs/heads/", StringComparison.Ordinal))?[18..];
            string id = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(OperatingSystem.IsWindows() ? path.ToUpperInvariant() : path)));
            bool missing = fields.Any(field => field.StartsWith("prunable", StringComparison.Ordinal))
                || !Directory.Exists(path) || !File.Exists(Path.Join(path, ".git")) && !Directory.Exists(Path.Join(path, ".git"));
            var location = new RepositoryWorktreeLocation(id, path, branch, missing);
            if (WorkspacePath.Comparer.Equals(path, mainPath))
            {
                worktrees.Insert(0, location);
            }
            else
            {
                worktrees.Add(location);
            }
        }

        return worktrees.ToArray();
    }

    private static async Task<RepositoryWorktreeStatistics> ReadStatisticsAsync(GitCheckout main, RepositoryWorktreeLocation location, string? baseCommit,
        CancellationToken cancellationToken)
    {
        if (location.Missing)
        {
            return new(location);
        }

        GitWorktreeTopology topology;
        try
        {
            topology = await GitWorktreeTopology.OpenAsync(main, location.Path, cancellationToken).ConfigureAwait(false);
        }
        catch (RepositoryChangesException error)
        {
            return new(location with { Missing = true }, StatsError: error.Message);
        }

        try
        {
            RepositoryWorktreeStatistics stats = await ReadVerifiedStatisticsAsync(topology.Checkout, location, baseCommit, cancellationToken)
                .ConfigureAwait(false);
            await topology.VerifyAsync(cancellationToken).ConfigureAwait(false);
            return stats;
        }
        catch (RepositoryChangesException error)
        {
            return new(location, StatsError: error.Message);
        }
    }

    private static async Task<RepositoryWorktreeStatistics> ReadVerifiedStatisticsAsync(GitCheckout tree, RepositoryWorktreeLocation location,
        string? baseCommit, CancellationToken cancellationToken)
    {
        int uncommitted = await ReadUncommittedAsync(tree, cancellationToken).ConfigureAwait(false);
        string? head = await GitRevision.CommitAsync(tree, "HEAD", cancellationToken).ConfigureAwait(false);
        if (head is null)
        {
            return new(location, Uncommitted: uncommitted, StatsError: "This checkout has no commits to compare.");
        }

        string log = await ReadAsync(tree, ["show", "-s", "--format=%cI%x00%an", head, "--"], cancellationToken).ConfigureAwait(false);
        string[] metadata = log.TrimEnd('\r', '\n').Split('\0', 2);
        if (metadata is not [string timestamp, string author] || timestamp.Length == 0)
        {
            throw new RepositoryChangesException("Git could not read the worktree's commit metadata.");
        }

        if (baseCommit is null)
        {
            return new(location, Uncommitted: uncommitted, LastCommit: timestamp, Author: author,
                StatsError: "No locally known default branch is available.");
        }

        string? mergeBase = await GitRevision.ResolveAsync(tree, ["merge-base", baseCommit, head], cancellationToken).ConfigureAwait(false);
        if (mergeBase is null)
        {
            return new(location, Uncommitted: uncommitted, LastCommit: timestamp, Author: author,
                StatsError: "This checkout has no common ancestor with the default branch.");
        }

        string diff = await ReadAsync(tree, ["diff", "--shortstat", "--no-ext-diff", "--no-textconv", "--no-color",
            "--find-renames", "--ignore-submodules=dirty", mergeBase, "--"], cancellationToken).ConfigureAwait(false);
        string count = await ReadAsync(tree, ["rev-list", "--count", $"{baseCommit}..{head}", "--"], cancellationToken).ConfigureAwait(false);
        Match stats = ShortStats().Match(diff);
        return new(location, Number(stats.Groups["files"]), Number(stats.Groups["added"]), Number(stats.Groups["deleted"]),
            Number(count.Trim()), uncommitted, timestamp, author);
    }

    private static async Task<int> ReadUncommittedAsync(GitCheckout checkout, CancellationToken cancellationToken)
    {
        string status = await ReadAsync(checkout, ["status", "--porcelain=v1", "--untracked-files=all", "-z"], cancellationToken).ConfigureAwait(false);
        string[] fields = status.Split('\0');
        int count = 0;
        for (var index = 0; index < fields.Length && fields[index].Length >= 3; index++)
        {
            count++;
            if (fields[index][0] is 'R' or 'C' || fields[index][1] is 'R' or 'C')
            {
                index++;
            }
        }

        return count;
    }

    private static async Task<string> ReadAsync(GitCheckout checkout, string[] arguments, CancellationToken cancellationToken)
    {
        GitDiffResult result = await GitDiffCommand.RunAsync(checkout, arguments, ListLimit, null, cancellationToken).ConfigureAwait(false);
        if (result.ExitCode != 0 || result.Truncated)
        {
            throw new RepositoryChangesException("Git could not read this worktree. Check that the checkout and its index are accessible.");
        }

        return result.Output;
    }

    private static int Number(Group group) => group.Success ? Number(group.Value) : 0;

    private static int Number(string digits) => int.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out int value)
        ? value
        : throw new RepositoryChangesException("Git returned an unsupported worktree count.");

    [GeneratedRegex(@"(?<=git version )\d+\.\d+\.\d+", RegexOptions.CultureInvariant)]
    private static partial Regex GitVersion();

    [GeneratedRegex(@"(?<files>\d+) files? changed(?:, (?<added>\d+) insertions?\(\+\))?(?:, (?<deleted>\d+) deletions?\(-\))?", RegexOptions.CultureInvariant)]
    private static partial Regex ShortStats();
}
