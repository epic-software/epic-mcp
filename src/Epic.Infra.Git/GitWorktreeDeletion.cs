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
        var pathFingerprints = new Dictionary<string, string>(WorkspacePath.Comparer);
        var targetEntries = new Dictionary<string, string>(WorkspacePath.Comparer);
        var missing = targets.Where(target => target.Missing).Select(target => target.Path).ToHashSet(WorkspacePath.Comparer);
        using var fingerprint = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        void Add(string value) => AppendFingerprint(fingerprint, value);

        foreach (string registration in registrations.Order(StringComparer.Ordinal))
        {
            Add(registration);
            string[] fields = registration.Split('\0');
            if (LocalRegistrationPath(fields) is { } path && targetPaths.Contains(path))
            {
                if (!targetEntries.TryAdd(path, registration))
                {
                    throw CannotInspect();
                }
                if (removingRepository && missing.Contains(path))
                {
                    string? registeredHead = fields.FirstOrDefault(field => field.StartsWith("HEAD ", StringComparison.Ordinal))?[5..];
                    if (registeredHead is null || registeredHead.Length is not (40 or 64) || !registeredHead.All(char.IsAsciiHexDigit)
                        || await GitRevision.CommitAsync(main, registeredHead, cancellationToken).ConfigureAwait(false) is not { } commit)
                    {
                        throw CannotInspect();
                    }
                    heads.Add(commit);
                }
            }

            if (removingRepository && fields[0].StartsWith("worktree ", StringComparison.Ordinal)
                && !targetPaths.Contains(LocalRegistrationPath(fields) ?? "") && !fields.Contains("bare", StringComparer.Ordinal))
            {
                outside.Add(Branch(fields) ?? $"Outside worktree {outside.Count + 1}");
            }
        }

        string refs = await ReadAsync(main, ["for-each-ref", "--format=%(refname)%00%(objectname)"], cancellationToken, strictUtf8: true).ConfigureAwait(false);
        Add(refs);
        foreach (RepositoryWorktreeLocation target in targets.Where(location => !location.Missing).OrderBy(location => location.Id, StringComparer.Ordinal))
        {
            cancellationToken.ThrowIfCancellationRequested();
            GitWorktreeTopology topology = await GitWorktreeTopology.OpenAsync(main, target.Path, cancellationToken).ConfigureAwait(false);
            GitCheckout tree = topology.Checkout;
            using var targetFingerprint = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            void AddTarget(string value)
            {
                Add(value);
                AppendFingerprint(targetFingerprint, value);
            }

            if (!targetEntries.TryGetValue(target.Path, out string? registration))
            {
                throw CannotInspect();
            }
            AppendFingerprint(targetFingerprint, registration);
            AppendFingerprint(targetFingerprint, refs);
            AddTarget(target.Id);
            string directory = topology.Root.ToString();
            directories.Add(target.Path, directory);
            AddTarget(directory);
            AddTarget(topology.Admin.ToString());
            AddTarget(topology.Common.ToString());
            string label = target.Branch ?? "Detached checkout";
            if (await GitRevision.CommitAsync(tree, "HEAD", cancellationToken).ConfigureAwait(false) is { } head)
            {
                heads.Add(head);
                AddTarget(head);
                if (!removingRepository && !await HasSurvivingRefAsync(main, head, cancellationToken).ConfigureAwait(false))
                {
                    localWork.Add("The detached worktree has commits without a surviving branch or tag.");
                }
            }

            HashSet<string> submodules = await InspectSubmodulesAsync(tree, AddTarget, localWork, cancellationToken).ConfigureAwait(false);
            string status = await ReadAsync(tree, ["status", "--porcelain=v1", "--no-renames", "--ignore-submodules=none",
                "--untracked-files=all", "--ignored", "-z"], cancellationToken, strictUtf8: true).ConfigureAwait(false);
            AddTarget(status);
            string staged = await ReadAsync(tree, ["diff", "--cached", "--raw", "--no-abbrev", "--no-renames", "-z", "--"],
                cancellationToken, strictUtf8: true).ConfigureAwait(false);
            AddTarget(staged);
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
                if (!submodules.Contains(path))
                {
                    await AddFileAsync(path, tree, AddTarget, cancellationToken).ConfigureAwait(false);
                }
            }

            string flagged = await ReadAsync(tree, ["ls-files", "-v", "-z"], cancellationToken, 32 * 1024 * 1024, strictUtf8: true).ConfigureAwait(false);
            foreach (string entry in flagged.Split('\0', StringSplitOptions.RemoveEmptyEntries))
            {
                if (entry.Length > 2 && (entry[0] == 'S' || char.IsAsciiLetterLower(entry[0])))
                {
                    string path = Path.GetFullPath(entry[2..], tree.Path);
                    if (File.Exists(path) || Directory.Exists(path))
                    {
                        AddTarget(entry);
                        if (!submodules.Contains(path))
                        {
                            await AddFileAsync(path, tree, AddTarget, cancellationToken).ConfigureAwait(false);
                        }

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
            pathFingerprints.Add(target.Path, Convert.ToHexStringLower(targetFingerprint.GetHashAndReset()));
        }

        if (removingRepository)
        {
            ReviewPrivateRefs(refs, "Repository", localWork);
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

        return new(Convert.ToHexStringLower(fingerprint.GetHashAndReset()), localWork.ToArray(), outside.ToArray())
        {
            Directories = directories,
            PathFingerprints = pathFingerprints
        };
    }

    private static void AppendFingerprint(IncrementalHash fingerprint, string value)
    {
        byte[] bytes = Encoding.UTF8.GetBytes(value);
        fingerprint.AppendData(BitConverter.GetBytes(bytes.Length));
        fingerprint.AppendData(bytes);
    }

    /// <summary>
    /// Checks whether a branch, remote-tracking branch or tag keeps a commit reachable independently of the worktree.
    /// </summary>
    internal static async Task<bool> HasSurvivingRefAsync(GitCheckout checkout, string commit, CancellationToken cancellationToken) =>
        (await ReadAsync(checkout, ["for-each-ref", "--count=1", "--contains", commit,
            "--format=%(refname)", "refs/heads", "refs/remotes", "refs/tags"], cancellationToken).ConfigureAwait(false)).Length > 0;

    private static void ReviewPrivateRefs(string refs, string label, List<string> localWork)
    {
        int privateRefs = refs.Split('\n', StringSplitOptions.RemoveEmptyEntries).Count(line =>
            !line.StartsWith("refs/heads/", StringComparison.Ordinal) && !line.StartsWith("refs/tags/", StringComparison.Ordinal)
            && !line.StartsWith("refs/remotes/", StringComparison.Ordinal) && !line.StartsWith("refs/stash\0", StringComparison.Ordinal));
        if (privateRefs > 0)
        {
            localWork.Add($"{label}: {privateRefs} local Git ref(s) outside branches, tags and remotes");
        }
    }

    private static async Task<HashSet<string>> InspectSubmodulesAsync(GitCheckout checkout, Action<string> add,
        List<string> localWork, CancellationToken cancellationToken)
    {
        var initialized = new HashSet<string>(StringComparer.Ordinal);
        string index = await ReadAsync(checkout, ["ls-files", "--stage", "-z"], cancellationToken, 32 * 1024 * 1024,
            strictUtf8: true).ConfigureAwait(false);
        foreach (string entry in index.Split('\0', StringSplitOptions.RemoveEmptyEntries))
        {
            if (!entry.StartsWith("160000 ", StringComparison.Ordinal))
            {
                continue;
            }

            int separator = entry.IndexOf('\t', StringComparison.Ordinal);
            if (separator < 0)
            {
                throw CannotInspect();
            }

            string path = Path.GetFullPath(entry[(separator + 1)..], checkout.Path);
            string marker = Path.Join(path, ".git");
            if (!WorkspacePath.IsSafeDescendant(checkout.Path, marker))
            {
                throw CannotInspect();
            }

            if (!initialized.Add(path) || WorkspacePath.Attributes(marker) is null)
            {
                continue;
            }

            GitCheckout module = await GitDiffCommand.OpenAsync(path, cancellationToken).ConfigureAwait(false);
            string refs = await ReadAsync(module, ["for-each-ref", "--format=%(refname)%00%(objectname)"], cancellationToken,
                strictUtf8: true).ConfigureAwait(false);
            string? head = await GitRevision.CommitAsync(module, "HEAD", cancellationToken).ConfigureAwait(false);
            string[] heads = head is null ? [] : [head];
            string commits = await ReadAsync(module, ["rev-list", "--count", "--branches", "--tags", .. heads, "--not", "--remotes", "--"],
                cancellationToken).ConfigureAwait(false);
            string stash = await ReadAsync(module, ["stash", "list", "--format=%H"], cancellationToken).ConfigureAwait(false);
            string label = $"Submodule {entry[(separator + 1)..]}";
            add(entry);
            add(refs);
            add(head ?? "unborn");
            add(stash);
            ReviewPrivateRefs(refs, label, localWork);
            if (Number(commits.Trim()) > 0 || stash.Length > 0)
            {
                localWork.Add($"{label}: local commits or stashes");
            }

            _ = await InspectSubmodulesAsync(module, add, localWork, cancellationToken).ConfigureAwait(false);
            string changes = await ReadAsync(module, ["status", "--porcelain=v1", "--no-renames", "--ignore-submodules=all",
                "--untracked-files=all", "--ignored", "-z"], cancellationToken, strictUtf8: true).ConfigureAwait(false);
            if (changes.Length > 0)
            {
                // Submodule metadata and working files have separate roots. Refuse rather than approve an incomplete inventory.
                throw CannotInspect();
            }
        }

        return initialized;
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
