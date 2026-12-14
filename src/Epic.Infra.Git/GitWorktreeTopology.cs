using Epic.Workspace;
using Epic.Workspace.Domain;

namespace Epic.Infra.Git;

/// <summary>
/// Binds Git reads to the registered parent and the linked worktree's own administrative directory.
/// </summary>
internal sealed record GitWorktreeTopology(GitCheckout Checkout, DirectoryIdentity Root, DirectoryIdentity Common, DirectoryIdentity Admin,
    string AdminPath)
{
    private const string Unavailable = "This worktree no longer belongs to the registered checkout. Refresh the list.";

    /// <summary>
    /// Opens a registered worktree only after verifying its Git and directory identities.
    /// </summary>
    internal static async Task<GitWorktreeTopology> OpenAsync(GitCheckout parent, string path, CancellationToken cancellationToken)
    {
        GitWorktreeTopology main = await ReadAsync(parent.Path, cancellationToken).ConfigureAwait(false);
        if (string.Equals(parent.Path, path, StringComparison.Ordinal)
            || WorkspacePath.Comparer.Equals(parent.Path, path) && Identity(path) == main.Root)
        {
            return main with { Checkout = parent };
        }

        GitWorktreeTopology child = await ReadAsync(path, cancellationToken).ConfigureAwait(false);
        if (child.Common != main.Common || child.Admin == main.Admin)
        {
            throw new RepositoryChangesException(Unavailable);
        }

        await child.RequireBacklinkAsync(cancellationToken).ConfigureAwait(false);
        GitCheckout checkout = await GitDiffCommand.OpenAsync(path, cancellationToken).ConfigureAwait(false);
        return child with { Checkout = checkout };
    }

    /// <summary>
    /// Refuses to return results from a checkout that changed while Git was reading it.
    /// </summary>
    internal async Task VerifyAsync(CancellationToken cancellationToken)
    {
        GitWorktreeTopology current = await ReadAsync(Checkout.Path, cancellationToken).ConfigureAwait(false);
        if (current.Root != Root || current.Common != Common || current.Admin != Admin)
        {
            throw new RepositoryChangesException(Unavailable);
        }

        if (Admin != Common)
        {
            await current.RequireBacklinkAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    internal static string ReadDirectoryIdentity(string path) => Identity(path).ToString();

    private static async Task<GitWorktreeTopology> ReadAsync(string path, CancellationToken cancellationToken)
    {
        var checkout = new GitCheckout(path, []);
        GitDiffResult result = await GitDiffCommand.RunAsync(checkout,
            ["rev-parse", "--path-format=absolute", "--show-toplevel", "--git-common-dir", "--absolute-git-dir"],
            32 * 1024, null, cancellationToken).ConfigureAwait(false);
        string[] lines = result.Output.TrimEnd('\r', '\n').Split('\n').Select(value => value.TrimEnd('\r')).ToArray();
        if (result.ExitCode != 0 || result.Truncated || lines is not [string root, string common, string admin]
            || !CheckoutLocation.IsLocal(root) || !CheckoutLocation.IsLocal(common) || !CheckoutLocation.IsLocal(admin))
        {
            throw new RepositoryChangesException(Unavailable);
        }

        DirectoryIdentity identity = Identity(path);
        if (Identity(root) != identity)
        {
            throw new RepositoryChangesException(Unavailable);
        }

        DirectoryIdentity shared = Identity(common);
        DirectoryIdentity privateDirectory = Identity(admin);
        if (shared != privateDirectory)
        {
            string registered = Path.Combine(common, "worktrees");
            string? parent = Path.GetDirectoryName(admin);
            if (parent is null || Identity(parent) != Identity(registered))
            {
                throw new RepositoryChangesException(Unavailable);
            }
        }

        return new(checkout, identity, shared, privateDirectory, admin);
    }

    private async Task RequireBacklinkAsync(CancellationToken cancellationToken)
    {
        var buffer = new char[4096];
        string marker;
        try
        {
            using StreamReader reader = File.OpenText(Path.Combine(AdminPath, "gitdir"));
            int count = await reader.ReadBlockAsync(buffer, cancellationToken).ConfigureAwait(false);
            if (count == buffer.Length)
            {
                throw new RepositoryChangesException(Unavailable);
            }

            marker = Path.GetFullPath(new string(buffer, 0, count).TrimEnd('\r', '\n'), AdminPath);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException)
        {
            throw new RepositoryChangesException(Unavailable);
        }

        string? directory = Path.GetDirectoryName(marker);
        if (!CheckoutLocation.IsLocal(marker) || Path.GetFileName(marker) != ".git" || directory is null || Identity(directory) != Root)
        {
            throw new RepositoryChangesException(Unavailable);
        }
    }

    private static DirectoryIdentity Identity(string path)
    {
        try
        {
            return DirectoryIdentity.Read(path);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            throw new RepositoryChangesException(Unavailable);
        }
    }
}
