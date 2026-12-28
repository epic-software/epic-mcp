using Epic.Workspace;
namespace Epic.Infra.Git;

/// <summary>
/// Maps Git comparisons to separate repository change layers.
/// </summary>
/// <remarks>
/// File and commit listings are capped at 2 MiB of Git output. Patches are capped at 256 KiB and
/// 4,000 newline characters. Oversized patches return tooLarge; oversized listings fail explicitly.
/// Reads use locally available refs and objects and never fetch remote history.
/// </remarks>
public sealed class GitRepositoryDiffReader : IRepositoryDiffReader, IRepositoryHistoryReader
{
    private static readonly HashSet<int> s_noMatchExitCodes = [0, 1];
    private static readonly HashSet<int> s_untrackedPatchExitCodes = [1];
    private const int FileListLimit = 2 * 1024 * 1024;
    private const int PatchLimit = 256 * 1024;
    private const int PatchLineLimit = 4_000;
    private static readonly string[] DiffOptions = ["--no-ext-diff", "--no-textconv", "--no-color", "--find-renames", "--ignore-submodules=dirty", "--submodule=short"];

    /// <inheritdoc />
    public Task<RepositoryChangeList> ListAsync(string checkout, string comparison, string? commit, CancellationToken cancellationToken,
        string? worktreeId = null) =>
        ReadAsync(checkout, worktreeId, repository => comparison == "workingTree"
            ? WorkingTreeAsync(repository, cancellationToken)
            : CommittedAsync(repository, comparison, commit, cancellationToken), cancellationToken);

    /// <inheritdoc />
    public Task<RepositoryPatch> PatchAsync(string checkout, RepositoryChangeList changes, RepositoryChangedFile file,
        CancellationToken cancellationToken, string? worktreeId = null) =>
        ReadAsync(checkout, worktreeId, repository => PatchAsync(repository, changes, file, cancellationToken), cancellationToken);

    private static async Task<RepositoryPatch> PatchAsync(GitCheckout repository, RepositoryChangeList changes, RepositoryChangedFile file,
        CancellationToken cancellationToken)
    {
        if (file.Layer == "conflict")
        {
            return new("conflict");
        }

        var untracked = file.Status == "?";
        if (untracked && file.Path.EndsWith('/'))
        {
            return new("directory");
        }

        string[] endpoints = file.Layer switch
        {
            "committed" => [changes.BaseCommit!, changes.HeadCommit!],
            "staged" when changes.HeadCommit is not null => ["--cached", changes.HeadCommit],
            "staged" => ["--cached"],
            _ => []
        };
        string[] paths = file.OldPath is null ? [file.Path] : [file.OldPath, file.Path];
        string[] arguments = untracked
            ? ["diff", "--no-index", "--no-ext-diff", "--no-textconv", "--no-color", "--unified=3", "--", "/dev/null", file.Path]
            : ["diff", .. DiffOptions, "--patch", "--unified=3", .. endpoints, "--", .. paths];
        GitDiffResult result = await GitDiffCommand.RunAsync(repository, arguments, PatchLimit,
            untracked ? s_untrackedPatchExitCodes : null, cancellationToken, allowTruncation: true);
        if (result.Truncated)
        {
            return new("tooLarge");
        }

        if (result.ExitCode != (untracked ? 1 : 0))
        {
            throw new RepositoryChangesException("Git could not read this patch. Refresh the file list and try again.");
        }

        if (result.Output.Length == 0)
        {
            return new("empty");
        }
        // A small patch can still create thousands of elements in the browser.
        if (result.Output.Count(character => character == '\n') > PatchLineLimit)
        {
            return new("tooLarge");
        }

        if (result.Output.Split('\n').Any(line => line.StartsWith("Binary files ", StringComparison.Ordinal)))
        {
            return new("binary");
        }

        return new("text", result.Output);
    }

    private static async Task<RepositoryChangeList> WorkingTreeAsync(GitCheckout checkout, CancellationToken cancellationToken)
    {
        var output = await ListOutputAsync(checkout,
            ["status", "--porcelain=v2", "-z", "--branch", "--renames", "--untracked-files=all", "--ignore-submodules=dirty"], cancellationToken);
        var records = output.Split('\0');
        var files = new List<RepositoryChangedFile>();
        string? branch = null;
        string? head = null;
        for (var i = 0; i < records.Length; i++)
        {
            var record = records[i];
            if (record.StartsWith("# branch.oid ", StringComparison.Ordinal))
            {
                head = record[13..] is "(initial)" ? null : record[13..];
            }
            else if (record.StartsWith("# branch.head ", StringComparison.Ordinal))
            {
                branch = record[14..] is "(detached)" ? null : record[14..];
            }
            else if (record.StartsWith("? ", StringComparison.Ordinal))
            {
                files.Add(new("unstaged", "?", record[2..]));
            }
            else if (record.StartsWith("u ", StringComparison.Ordinal))
            {
                files.Add(new("conflict", "U", record.Split(' ', 11)[10]));
            }
            else if (record.StartsWith("1 ", StringComparison.Ordinal) || record.StartsWith("2 ", StringComparison.Ordinal))
            {
                var rename = record[0] == '2';
                var fields = record.Split(' ', rename ? 10 : 9);
                var originalPath = rename ? records[++i] : null;
                AddStatus(files, "staged", fields[1][0], fields[^1], originalPath);
                AddStatus(files, "unstaged", fields[1][1], fields[^1], originalPath);
            }
        }
        return new(branch, head, null, null, files.ToArray());
    }

    private static void AddStatus(List<RepositoryChangedFile> files, string layer, char status, string path, string? oldPath)
    {
        if (status != '.')
        {
            files.Add(new(layer, status.ToString(), path, status is 'R' or 'C' ? oldPath : null));
        }
    }

    private static async Task<RepositoryChangeList> CommittedAsync(GitCheckout checkout, string comparison, string? commit, CancellationToken cancellationToken)
    {
        var head = await GitRevision.CommitAsync(checkout, "HEAD", cancellationToken)
            ?? throw new RepositoryChangesException("This branch has no commits to compare.");
        var branch = await GitRevision.ResolveAsync(checkout, ["symbolic-ref", "--quiet", "--short", "HEAD"], cancellationToken);
        string baseRef;
        string mergeBase;
        if (comparison == "againstMain")
        {
            (baseRef, string main) = await GitRevision.BaseAsync(checkout, cancellationToken)
                ?? throw new RepositoryChangesException("No locally known default branch is available. Fetch the branch or choose a commit.");
            mergeBase = await GitRevision.ResolveAsync(checkout, ["merge-base", main, head], cancellationToken)
                ?? throw new RepositoryChangesException($"Git could not find a common ancestor with {baseRef} in this checkout.");
        }
        else if (comparison == "previousCommit")
        {
            baseRef = "HEAD^";
            mergeBase = await GitRevision.CommitAsync(checkout, head + "^", cancellationToken)
                ?? throw new RepositoryChangesException("This branch has no previous commit to compare.");
        }
        else
        {
            mergeBase = await GitRevision.CommitAsync(checkout, commit!.Trim(), cancellationToken)
                ?? throw new RepositoryChangesException("That commit is not available in this checkout. Choose a suggestion or enter a valid commit SHA.");
            baseRef = mergeBase[..8];
        }
        var output = await ListOutputAsync(checkout, ["diff", .. DiffOptions, "--name-status", "-z", mergeBase, head, "--"], cancellationToken);
        var records = output.Split('\0');
        var files = new List<RepositoryChangedFile>();
        for (var i = 0; i < records.Length - 1;)
        {
            var status = records[i++][0];
            var oldPath = status is 'R' or 'C' ? records[i++] : null;
            files.Add(new("committed", status.ToString(), records[i++], oldPath));
        }
        return new(branch, head, baseRef, mergeBase, files.ToArray(), comparison, comparison == "againstCommit" ? mergeBase : null);
    }

    /// <inheritdoc />
    public Task<RepositoryCommit[]> CommitsAsync(string checkout, string? query, CancellationToken cancellationToken, string? worktreeId = null) =>
        ReadAsync(checkout, worktreeId, repository => CommitsAsync(repository, query, cancellationToken), cancellationToken);

    private const string CommitFormat = "--format=%H%x00%h%x00%s%x00%an%x00%cI%x00";

    /// <inheritdoc />
    public async Task<RepositoryBranchHistory> MainActivityAsync(string checkout, CancellationToken cancellationToken)
    {
        GitCheckout repository = await GitDiffCommand.OpenAsync(checkout, cancellationToken);
        if (await GitRevision.DefaultBranchAsync(repository, cancellationToken) is not { } branch)
        {
            return new(null, null, []);
        }

        if (branch.Commit is null)
        {
            return new(branch.Name, null, []);
        }

        string output = await ListOutputAsync(repository, ["log", "--first-parent", "--max-count=25", CommitFormat, branch.Commit, "--"], cancellationToken);
        var commits = new List<RepositoryCommit>();
        AddCommits(output, commits);
        return new(branch.Name, branch.Branch, [.. commits]);
    }

    private static async Task<RepositoryCommit[]> CommitsAsync(GitCheckout repository, string? query, CancellationToken cancellationToken)
    {
        var head = await GitRevision.CommitAsync(repository, "HEAD", cancellationToken);
        if (head is null)
        {
            return [];
        }

        var commits = new List<RepositoryCommit>();
        if (!string.IsNullOrEmpty(query) && query.Length >= 4 && query.All(Uri.IsHexDigit))
        {
            var exact = await GitRevision.CommitAsync(repository, query, cancellationToken);
            if (exact is not null)
            {
                AddCommits(await ListOutputAsync(repository, ["show", "--no-patch", CommitFormat, exact, "--"], cancellationToken, s_noMatchExitCodes), commits);
            }
        }
        string[] search = string.IsNullOrEmpty(query) ? [] : ["--fixed-strings", "--regexp-ignore-case", "--grep=" + query];
        var output = await ListOutputAsync(repository, ["log", "--all", "--max-count=40", CommitFormat, .. search, head, "--"], cancellationToken, s_noMatchExitCodes);
        AddCommits(output, commits);
        return commits.DistinctBy(commit => commit.Sha).Take(40).ToArray();
    }

    private static async Task<T> ReadAsync<T>(string checkout, string? worktreeId, Func<GitCheckout, Task<T>> read,
        CancellationToken cancellationToken)
    {
        if (worktreeId is null)
        {
            return await read(await GitDiffCommand.OpenAsync(checkout, cancellationToken));
        }

        GitWorktreeTopology topology = await GitWorktreeReader.OpenForReadAsync(checkout, worktreeId, cancellationToken);
        T result = await read(topology.Checkout);
        await topology.VerifyAsync(cancellationToken);
        return result;
    }

    private static void AddCommits(string output, List<RepositoryCommit> commits)
    {
        var fields = output.Split('\0');
        for (var i = 0; i + 4 < fields.Length; i += 5)
        {
            commits.Add(new(fields[i].TrimStart('\r', '\n'), fields[i + 1], fields[i + 2], fields[i + 3], fields[i + 4]));
        }
    }

    private static async Task<string> ListOutputAsync(GitCheckout checkout, string[] arguments, CancellationToken cancellationToken,
        IReadOnlySet<int>? acceptedExitCodes = null)
    {
        GitDiffResult result = await GitDiffCommand.RunAsync(checkout, arguments, FileListLimit, acceptedExitCodes, cancellationToken);
        if (result.Truncated)
        {
            throw new RepositoryChangesException("This comparison contains too many changes to list.");
        }

        if (result.ExitCode != 0)
        {
            throw new RepositoryChangesException("Git could not list changes. Check that the registered checkout is accessible.");
        }

        return result.Output;
    }
}
