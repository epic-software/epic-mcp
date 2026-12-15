using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using Epic.Reviews.Contracts;
using Epic.Workspace.Contracts;

namespace Epic.Modules.Reviews.Live;

/// <summary>The runner sees only explicitly selected tracked blobs, never a working directory.</summary>
internal sealed record SourceTree(string Repository, string Branch, string Head, string Tree, Dictionary<string, string> Files);

/// <summary>Resolve the directory through Workspace instead of accepting a caller-supplied path.</summary>
internal sealed class ReviewCheckout(IWorkspaceRepositoryAssignments assignments)
{
    /// <summary>Only repositories that can be inspected on this PC are offered.</summary>
    internal RepositoryCheckout[] Choices(Guid workspace) =>
        [.. assignments.ListRepositories(workspace).Where(x => !string.IsNullOrEmpty(x.CheckoutPath))];

    /// <summary>Read the selected blobs at a clean HEAD. Repeating this gate at verification rejects drift.</summary>
    internal async Task<SourceTree> CaptureAsync(Guid workspace, Guid repository, string[] paths, CancellationToken token)
    {
        string path = Choices(workspace).SingleOrDefault(x => x.RepositoryId == repository)?.CheckoutPath
            ?? throw new ReviewValidationException("Map the repository to a checkout in this workspace.");
        if (paths.Length is < 1 or > 12 || paths.Any(x => string.IsNullOrWhiteSpace(x) || x.Length > 320 ||
            x.StartsWith('/', StringComparison.Ordinal) || x.Contains('\\', StringComparison.Ordinal) || x.Contains(':', StringComparison.Ordinal) || x.Any(char.IsControl) ||
            x.Split('/').Any(s => s is "." or ".." or "" or ".git")) || paths.Distinct(StringComparer.Ordinal).Count() != paths.Length)
        {
            throw new ReviewValidationException("Choose 1 to 12 distinct tracked files using repository-relative paths and forward slashes.");
        }

        Task<string> Git(params string[] args) => ReadAsync(path, args, token);
        string origin = await Git("remote", "get-url", "origin");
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

        string head = await Git("rev-parse", "--verify", "HEAD");
        string branch = await Git("symbolic-ref", "--short", "HEAD");
        string tree = await Git("rev-parse", "HEAD^{tree}");
        if ((await Git("rev-parse", "--show-prefix")).Length != 0 ||
            (await Git("status", "--porcelain=v1", "--untracked-files=all", "--ignore-submodules=none")).Length != 0 ||
            (await Git("ls-files", "-v")).Split('\n').Any(x => x.Length != 0 && x[0] != 'H'))
        {
            throw new ReviewValidationException("The checkout is dirty, sparse or hides changes. Clean it and start a new scan.");
        }

        Dictionary<string, string> files = new(StringComparer.Ordinal);
        long total = 0;
        foreach (string file in paths)
        {
            string item = await Git("ls-tree", head, "--", file);
            if (!item.StartsWith("100644 blob ", StringComparison.Ordinal) && !item.StartsWith("100755 blob ", StringComparison.Ordinal))
            {
                throw new ReviewValidationException("Every selected file must be a regular file tracked at the displayed commit.");
            }

            string blob = item.Split('\t')[0].Split(' ')[2];
            if (!long.TryParse(await Git("cat-file", "-s", blob), out long size) || (total += size) > 96000)
            {
                throw new ReviewValidationException("Select at most 96 KB of source for one scan.");
            }

            string text = await ReadAsync(path, ["cat-file", "blob", blob], token, trim: false);
            if (text.Contains('\0', StringComparison.Ordinal) || string.IsNullOrWhiteSpace(text))
            {
                throw new ReviewValidationException("Select nonempty UTF-8 source files.");
            }

            files.Add(file, text);
        }

        if (await Git("rev-parse", "HEAD") != head || await Git("symbolic-ref", "--short", "HEAD") != branch)
        {
            throw new ReviewValidationException("HEAD changed while reading the source.");
        }

        return new(Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(canonical))), branch, head, tree, files);
    }

    private static async Task<string> ReadAsync(string path, string[] args, CancellationToken token, bool trim = true)
    {
        ProcessStartInfo info = new("git")
        {
            WorkingDirectory = path, RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
            UseShellExecute = false, StandardOutputEncoding = new UTF8Encoding(false, true), CreateNoWindow = true
        };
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
