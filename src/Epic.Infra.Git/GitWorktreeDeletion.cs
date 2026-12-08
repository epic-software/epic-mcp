using System.Security.Cryptography;
using System.Text;
using Epic.Workspace;

namespace Epic.Infra.Git;

public sealed partial class GitWorktreeReader
{
    /// <inheritdoc />
    public async Task<CheckoutDeletionInspection> InspectDeletionAsync(string checkout, IReadOnlyList<RepositoryWorktreeLocation> targets,
        bool removingRepository, CancellationToken cancellationToken)
    {
        GitCheckout main = await GitDiffCommand.OpenAsync(checkout, cancellationToken).ConfigureAwait(false);
        string[] registrations = await RegistrationEntriesAsync(main, cancellationToken).ConfigureAwait(false);
        var targetPaths = targets.Select(target => target.Path).ToHashSet(WorkspacePath.Comparer);
        var localWork = new List<string>();
        var outside = new List<string>();
        var heads = new List<string>();
        var directories = new Dictionary<string, string>(WorkspacePath.Comparer);
        using var fingerprint = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        void Add(string value)
        {
            byte[] bytes = Encoding.UTF8.GetBytes(value);
            fingerprint.AppendData(BitConverter.GetBytes(bytes.Length));
            fingerprint.AppendData(bytes);
        }

        foreach (string registration in registrations.Order(StringComparer.Ordinal))
        {
            Add(registration);
            string[] fields = registration.Split('\0');
            if (removingRepository && fields[0].StartsWith("worktree ", StringComparison.Ordinal)
                && !targetPaths.Contains(LocalRegistrationPath(fields) ?? "") && !fields.Contains("bare", StringComparer.Ordinal))
            {
                outside.Add(Branch(fields) ?? $"Outside worktree {outside.Count + 1}");
            }
        }

        string refs = await ReadAsync(main, ["for-each-ref", "--format=%(refname)%00%(objectname)"], cancellationToken).ConfigureAwait(false);
        Add(refs);
        foreach (RepositoryWorktreeLocation target in targets.OrderBy(location => location.Id, StringComparer.Ordinal))
        {
            cancellationToken.ThrowIfCancellationRequested();
            GitWorktreeTopology topology = await GitWorktreeTopology.OpenAsync(main, target.Path, cancellationToken).ConfigureAwait(false);
            GitCheckout tree = topology.Checkout;
            Add(target.Id);
            string directory = topology.Root.ToString();
            directories.Add(target.Path, directory);
            Add(directory);
            Add(topology.Admin.ToString());
            Add(topology.Common.ToString());
            string label = target.Branch ?? "Detached checkout";
            if (await GitRevision.CommitAsync(tree, "HEAD", cancellationToken).ConfigureAwait(false) is { } head)
            {
                heads.Add(head);
                Add(head);
                if (!removingRepository)
                {
                    string surviving = await ReadAsync(main, ["for-each-ref", "--count=1", "--contains", head,
                        "--format=%(refname)", "refs/heads", "refs/remotes", "refs/tags"], cancellationToken).ConfigureAwait(false);
                    if (surviving.Length == 0)
                    {
                        localWork.Add("The detached worktree has commits without a surviving branch or tag.");
                    }
                }
            }

            string status = await ReadAsync(tree, ["status", "--porcelain=v1", "--no-renames", "--ignore-submodules=none",
                "--untracked-files=all", "--ignored", "-z"], cancellationToken).ConfigureAwait(false);
            Add(status);
            string staged = await ReadAsync(tree, ["diff", "--cached", "--raw", "--no-abbrev", "--no-renames", "-z", "--"],
                cancellationToken).ConfigureAwait(false);
            Add(staged);
            var changed = 0;
            var ignored = 0;
            foreach (string entry in status.Split('\0', StringSplitOptions.RemoveEmptyEntries))
            {
                if (entry.Length < 4)
                {
                    throw CannotInspect();
                }

                bool isIgnored = entry.StartsWith("!! ", StringComparison.Ordinal);
                if (isIgnored)
                {
                    ignored++;
                }
                else
                {
                    changed++;
                }

                string path = Path.GetFullPath(entry[3..], tree.Path);
                await AddFileAsync(path, tree, Add, cancellationToken).ConfigureAwait(false);
            }

            string flagged = await ReadAsync(tree, ["ls-files", "-v", "-z"], cancellationToken, 32 * 1024 * 1024).ConfigureAwait(false);
            foreach (string entry in flagged.Split('\0', StringSplitOptions.RemoveEmptyEntries))
            {
                if (entry.Length > 2 && (entry[0] == 'S' || char.IsAsciiLetterLower(entry[0])))
                {
                    string path = Path.GetFullPath(entry[2..], tree.Path);
                    if (File.Exists(path) || Directory.Exists(path))
                    {
                        Add(entry);
                        await AddFileAsync(path, tree, Add, cancellationToken).ConfigureAwait(false);
                        changed++;
                    }
                }
            }

            if (changed > 0)
            {
                localWork.Add($"{label}: {changed} file(s) with uncommitted changes");
            }

            if (ignored > 0)
            {
                localWork.Add($"{label}: {ignored} ignored local file(s)");
            }

            await topology.VerifyAsync(cancellationToken).ConfigureAwait(false);
        }

        if (removingRepository)
        {
            string commits = await ReadAsync(main, ["rev-list", "--count", "--branches", "--tags", .. heads, "--not", "--remotes", "--"],
                cancellationToken).ConfigureAwait(false);
            if (Number(commits.Trim()) > 0)
            {
                localWork.Add($"{commits.Trim()} commit(s) absent from remote-tracking branches");
            }

            string stashes = await ReadAsync(main, ["stash", "list", "--format=%H"], cancellationToken).ConfigureAwait(false);
            Add(stashes);
            if (stashes.Length > 0)
            {
                localWork.Add($"{stashes.Count(character => character == '\n')} stash(es)");
            }
        }

        return new(Convert.ToHexStringLower(fingerprint.GetHashAndReset()), localWork.ToArray(), outside.ToArray()) { Directories = directories };
    }

    private static async Task AddFileAsync(string path, GitCheckout tree, Action<string> add, CancellationToken cancellationToken)
    {
        try
        {
            string? parent = Path.GetDirectoryName(path);
            if (!WorkspacePath.Comparer.Equals(parent, tree.Path)
                && (parent is null || !WorkspacePath.IsSafeDescendant(tree.Path, parent)))
            {
                throw CannotInspect();
            }

            FileAttributes? attributes = WorkspacePath.Attributes(path);
            if (attributes is null)
            {
                add("missing");
                return;
            }

            if ((attributes.Value & FileAttributes.ReparsePoint) != 0)
            {
                add(new FileInfo(path).LinkTarget ?? throw CannotInspect());
                return;
            }

            // A directory here can be a nested repository or a submodule. Its structured state is outside this inspection.
            if ((attributes.Value & FileAttributes.Directory) != 0 || !WorkspacePath.IsSafeDescendant(tree.Path, path))
            {
                throw CannotInspect();
            }

            await using FileStream stream = File.OpenRead(path);
            long length = stream.Length;
            add(Convert.ToHexStringLower(await SHA256.HashDataAsync(stream, cancellationToken).ConfigureAwait(false)));
            if (length != stream.Length)
            {
                throw CannotInspect();
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException)
        {
            throw CannotInspect();
        }
    }

    private static RepositoryChangesException CannotInspect() =>
        new("Epic could not verify all checkout changes for deletion. Preserve the local work and try again.");
}
