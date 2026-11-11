namespace Epic.Labs.Workspace.Persistence;

/// <summary>
/// Maps Git comparisons to separate repository change layers.
/// </summary>
internal sealed class GitRepositoryDiffReader : IRepositoryDiffReader
{
    private const int FileListLimit = 2 * 1024 * 1024;
    private const int PatchLimit = 256 * 1024;
    private const int PatchLineLimit = 4_000;
    private static readonly string[] DiffOptions = ["--no-ext-diff", "--no-textconv", "--no-color", "--find-renames", "--ignore-submodules=dirty", "--submodule=short"];

    /// <inheritdoc />
    public Task<RepositoryChangeList> ListAsync(string checkout, bool againstMain, CancellationToken cancellationToken) =>
        againstMain ? CommittedAsync(checkout, cancellationToken) : WorkingTreeAsync(checkout, cancellationToken);

    /// <inheritdoc />
    public async Task<RepositoryPatch> PatchAsync(string checkout, RepositoryChangeList changes, RepositoryChangedFile file,
        CancellationToken cancellationToken)
    {
        if (file.Layer == "conflict") return new("conflict");

        var untracked = file.Status == "?";
        if (untracked && file.Path.EndsWith('/')) return new("directory");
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
            : ["diff", ..DiffOptions, "--patch", "--unified=3", ..endpoints, "--", ..paths];
        var result = await GitDiffCommand.RunAsync(checkout, arguments, PatchLimit, cancellationToken);
        if (result.Truncated) return new("tooLarge");
        if (result.ExitCode != (untracked ? 1 : 0))
            throw new RepositoryChangesException("Git could not read this patch. Refresh the file list and try again.");
        if (result.Output.Length == 0) return new("empty");
        // A small patch can still create thousands of elements in the browser.
        if (result.Output.Count(character => character == '\n') > PatchLineLimit) return new("tooLarge");
        if (result.Output.Split('\n').Any(line => line.StartsWith("Binary files ", StringComparison.Ordinal)))
            return new("binary");
        return new("text", result.Output);
    }

    private static async Task<RepositoryChangeList> WorkingTreeAsync(string checkout, CancellationToken cancellationToken)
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
                head = record[13..] is "(initial)" ? null : record[13..];
            else if (record.StartsWith("# branch.head ", StringComparison.Ordinal))
                branch = record[14..] is "(detached)" ? null : record[14..];
            else if (record.StartsWith("? ", StringComparison.Ordinal))
                files.Add(new("unstaged", "?", record[2..]));
            else if (record.StartsWith("u ", StringComparison.Ordinal))
                files.Add(new("conflict", "U", record.Split(' ', 11)[10]));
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
        if (status != '.') files.Add(new(layer, status.ToString(), path, status is 'R' or 'C' ? oldPath : null));
    }

    private static async Task<RepositoryChangeList> CommittedAsync(string checkout, CancellationToken cancellationToken)
    {
        var head = await ResolveAsync(checkout, ["rev-parse", "--verify", "--quiet", "HEAD^{commit}"], cancellationToken)
            ?? throw new RepositoryChangesException("This branch has no commits to compare with main.");
        var branch = await ResolveAsync(checkout, ["symbolic-ref", "--quiet", "--short", "HEAD"], cancellationToken);
        var baseRef = "origin/main";
        var main = await ResolveAsync(checkout, ["rev-parse", "--verify", "--quiet", "refs/remotes/origin/main^{commit}"], cancellationToken);
        if (main is null)
        {
            baseRef = "main";
            main = await ResolveAsync(checkout, ["rev-parse", "--verify", "--quiet", "refs/heads/main^{commit}"], cancellationToken)
                ?? throw new RepositoryChangesException("No local main or origin/main ref is available for this comparison.");
        }
        var mergeBase = await ResolveAsync(checkout, ["merge-base", main, head], cancellationToken)
            ?? throw new RepositoryChangesException("Git could not find a common ancestor with main in this checkout.");
        var output = await ListOutputAsync(checkout, ["diff", ..DiffOptions, "--name-status", "-z", mergeBase, head, "--"], cancellationToken);
        var records = output.Split('\0');
        var files = new List<RepositoryChangedFile>();
        for (var i = 0; i < records.Length - 1;)
        {
            var status = records[i++][0];
            var oldPath = status is 'R' or 'C' ? records[i++] : null;
            files.Add(new("committed", status.ToString(), records[i++], oldPath));
        }
        return new(branch, head, baseRef, mergeBase, files.ToArray());
    }

    private static async Task<string?> ResolveAsync(string checkout, string[] arguments, CancellationToken cancellationToken)
    {
        var result = await GitDiffCommand.RunAsync(checkout, arguments, 4096, cancellationToken);
        if (result.ExitCode == 1 && !result.Truncated) return null;
        if (result.ExitCode != 0 || result.Truncated)
            throw new RepositoryChangesException("Git could not read the checkout history. Check that the registered checkout is accessible.");
        return result.Output.TrimEnd('\r', '\n');
    }

    private static async Task<string> ListOutputAsync(string checkout, string[] arguments, CancellationToken cancellationToken)
    {
        var result = await GitDiffCommand.RunAsync(checkout, arguments, FileListLimit, cancellationToken);
        if (result.Truncated) throw new RepositoryChangesException("This comparison contains too many changes to list.");
        if (result.ExitCode != 0) throw new RepositoryChangesException("Git could not list changes. Check that the registered checkout is accessible.");
        return result.Output;
    }
}
