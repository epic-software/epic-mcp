using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using Epic.Reviews.Contracts;
using Epic.Reviews.Live;
using Epic.Workspace.Contracts;

namespace Epic.Modules.Reviews.Live;

/// <summary>The runner sees only explicitly selected tracked blobs, never a working directory.</summary>
internal sealed record SourceTree(string Repository, string Branch, string Head, string Tree, Dictionary<string, string> Files);

/// <summary>The app can show a few committed lines without attaching source to the signed finding.</summary>
internal sealed record ReviewExcerpt(int FirstLine, int Line, string[] Lines);

/// <summary>Resolve the directory through Workspace instead of accepting a caller-supplied path.</summary>
internal sealed class ReviewCheckout(IWorkspaceRepositoryAssignments assignments)
{
    private static readonly string[] s_operations = ["MERGE_HEAD", "CHERRY_PICK_HEAD", "REVERT_HEAD", "rebase-apply", "rebase-merge", "sequencer", "index.lock"];

    /// <summary>Only repositories that can be inspected on this PC are offered.</summary>
    internal RepositoryCheckout[] Choices(Guid workspace) =>
        [.. assignments.ListRepositories(workspace).Where(x => !string.IsNullOrEmpty(x.CheckoutPath))];

    /// <summary>Inspect the mapped checkout before any independent work.</summary>
    internal ReviewIsolation Observe(Guid workspace, Guid repository) =>
        new(Choices(workspace).SingleOrDefault(x => x.RepositoryId == repository)?.CheckoutPath
            ?? throw new ReviewValidationException("Map the repository to a checkout in this workspace."));

    /// <summary>Read the selected blobs at a clean HEAD. Repeating this gate at verification rejects drift.</summary>
    internal async Task<SourceTree> CaptureAsync(Guid workspace, Guid repository, string[] paths, CancellationToken token)
    {
        string path = Choices(workspace).SingleOrDefault(x => x.RepositoryId == repository)?.CheckoutPath
            ?? throw new ReviewValidationException("Map the repository to a checkout in this workspace.");
        if (paths.Length is < 1 or > 12 || paths.Any(InvalidFile) || paths.Distinct(StringComparer.Ordinal).Count() != paths.Length)
        {
            throw new ReviewValidationException("Choose 1 to 12 distinct tracked files using repository-relative paths and forward slashes.");
        }

        Task<string> Git(params string[] args) => ReadAsync(path, args, token);
        string fingerprint = await FingerprintAsync(path, token);
        string head = await Git("rev-parse", "--verify", "HEAD");
        string branch = await Git("symbolic-ref", "--short", "HEAD");
        string tree = await Git("rev-parse", "HEAD^{tree}");
        string gitDir = await Git("rev-parse", "--absolute-git-dir");
        if (s_operations
            .Select(name => Path.Combine(gitDir, name)).Any(p => Directory.Exists(p) || File.Exists(p)) ||
            (await Git("rev-parse", "--show-prefix")).Length != 0 ||
            (await Git("status", "--porcelain=v1", "--untracked-files=all", "--ignore-submodules=none")).Length != 0 ||
            (await Git("ls-files", "-v")).Split('\n').Any(x => x.Length != 0 && x[0] != 'H'))
        {
            throw new ReviewValidationException("The checkout is dirty, sparse or hides changes. Clean it and start a new scan.");
        }

        Dictionary<string, string> files = new(StringComparer.Ordinal);
        long total = 0;
        foreach (string file in paths)
        {
            (string text, long size) = await BlobAsync(path, head, file, 96000 - total, token);
            total += size;
            files.Add(file, text);
        }

        if (await Git("rev-parse", "HEAD") != head || await Git("symbolic-ref", "--short", "HEAD") != branch)
        {
            throw new ReviewValidationException("HEAD changed while reading the source.");
        }

        return new(fingerprint, branch, head, tree, files);
    }

    /// <summary>Only a recorded finding can select the repository, revision and source line.</summary>
    internal async Task<ReviewExcerpt?> ExcerptAsync(Guid workspace, SharedReview finding, CancellationToken token)
    {
        int split = finding.Location.LastIndexOf(':', StringComparison.Ordinal);
        if (split <= 0 || !int.TryParse(finding.Location.AsSpan(split + 1), out int line) || line < 1 ||
            finding.Head.Length is not (40 or 64) || !finding.Head.All(char.IsAsciiHexDigit) || InvalidFile(finding.Location[..split]))
        {
            return null;
        }

        foreach (RepositoryCheckout repo in Choices(workspace))
        {
            string path = repo.CheckoutPath!;
            try
            {
                if (!Directory.Exists(path) || await FingerprintAsync(path, token) != finding.Repository ||
                    (await ReadAsync(path, ["rev-parse", "--show-prefix"], token)).Length != 0)
                {
                    continue;
                }

                (string text, _) = await BlobAsync(path, finding.Head, finding.Location[..split], 96000, token, localOnly: true);
                string[] lines = text.ReplaceLineEndings("\n").TrimEnd('\n').Split('\n');
                if (line > lines.Length)
                {
                    return null;
                }

                int first = Math.Max(1, line - 2);
                return new(first, line, lines[(first - 1)..Math.Min(line + 2, lines.Length)]);
            }
            catch (Exception error) when (error is ReviewValidationException or IOException or DecoderFallbackException or System.ComponentModel.Win32Exception)
            {
                token.ThrowIfCancellationRequested();
                // Another checkout may have the original commit.
            }
        }

        return null;
    }

    private static bool InvalidFile(string x) => string.IsNullOrWhiteSpace(x) || x.Length > 320 ||
        x.StartsWith('/', StringComparison.Ordinal) || x.Contains('\\', StringComparison.Ordinal) || x.Contains(':', StringComparison.Ordinal) || x.Any(char.IsControl) ||
        x.Split('/').Any(s => s is "." or ".." or "" or ".git");

    private static async Task<string> FingerprintAsync(string path, CancellationToken token)
    {
        string origin = await ReadAsync(path, ["remote", "get-url", "origin"], token);
        int separator = origin.IndexOf(':', StringComparison.Ordinal);
        if (origin.StartsWith("git@", StringComparison.Ordinal) && separator > 4)
        {
            origin = "ssh://" + origin[..separator] + "/" + origin[(separator + 1)..];
        }

        if (!Uri.TryCreate(origin, UriKind.Absolute, out Uri? address) || address.Scheme is not ("https" or "ssh"))
        {
            throw new ReviewValidationException("The checkout needs an HTTPS or SSH origin for the repository binding.");
        }

        string canonical = address.IdnHost.ToLowerInvariant() + (address.IsDefaultPort ? "" : ":" + address.Port) + address.AbsolutePath.TrimEnd('/');
        if (canonical.EndsWith(".git", StringComparison.Ordinal))
        {
            canonical = canonical[..^4];
        }

        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(canonical)));
    }

    private static async Task<(string Text, long Size)> BlobAsync(string path, string head, string file, long remaining, CancellationToken token, bool localOnly = false)
    {
        string item = await ReadAsync(path, ["ls-tree", head, "--", file], token, localOnly: localOnly);
        if (!item.StartsWith("100644 blob ", StringComparison.Ordinal) && !item.StartsWith("100755 blob ", StringComparison.Ordinal))
        {
            throw new ReviewValidationException("Every selected file must be a regular file tracked at the displayed commit.");
        }

        string blob = item.Split('\t')[0].Split(' ')[2];
        if (!long.TryParse(await ReadAsync(path, ["cat-file", "-s", blob], token, localOnly: localOnly), out long size) || size > remaining)
        {
            throw new ReviewValidationException("Select at most 96 KB of source for one scan.");
        }

        string text = await ReadAsync(path, ["cat-file", "blob", blob], token, trim: false, localOnly: localOnly);
        if (text.Contains('\0', StringComparison.Ordinal) || string.IsNullOrWhiteSpace(text))
        {
            throw new ReviewValidationException("Select nonempty UTF-8 source files.");
        }

        return (text, size);
    }

    private static async Task<string> ReadAsync(string path, string[] args, CancellationToken token, bool trim = true, bool localOnly = false)
    {
        ProcessStartInfo info = new("git")
        {
            WorkingDirectory = path,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            StandardOutputEncoding = new UTF8Encoding(false, true),
            CreateNoWindow = true
        };
        // Opening evidence in a partial clone should never trigger a download.
        if (localOnly)
        {
            info.Environment["GIT_NO_LAZY_FETCH"] = "1";
        }

        string[] options = ["--no-optional-locks", "--no-replace-objects", "--literal-pathspecs", "-c", "core.fsmonitor=false"];
        foreach (string item in options.Concat(args))
        {
            info.ArgumentList.Add(item);
        }

        using Process process = Process.Start(info) ?? throw new ReviewValidationException("Git is unavailable.");
        // Git must never inherit the pipe on which the host is waiting for its next MCP request.
        process.StandardInput.Close();
        using CancellationTokenRegistration registration = token.Register(() => { if (!process.HasExited) { process.Kill(true); } });
        Task<string> errors = process.StandardError.ReadToEndAsync(token);
        string result = await process.StandardOutput.ReadToEndAsync(token);
        await process.WaitForExitAsync(token);
        if (process.ExitCode != 0 || !string.IsNullOrEmpty(await errors))
        {
            throw new ReviewValidationException("Git could not establish a clean local branch and readable source.");
        }

        return trim ? result.TrimEnd('\r', '\n') : result;
    }
}
