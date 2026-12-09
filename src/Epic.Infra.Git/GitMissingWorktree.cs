using System.Security.Cryptography;
using System.Text;
using Epic.Workspace;
using Epic.Workspace.Contracts;

namespace Epic.Infra.Git;

/// <summary>
/// Removes a single stale registration from a managed checkout's Git metadata.
/// </summary>
internal static class GitMissingWorktree
{
    private const string Unavailable = "This worktree is no longer eligible for removal as a missing entry. Refresh the list.";

    /// <summary>
    /// Inspects the selected registration and detaches it from Git's list once its current metadata is approved.
    /// </summary>
    internal static async Task<string?> ForgetAsync(GitCheckout checkout, string worktreeId,
        Func<CheckoutDeletionInspection, bool> approve, CancellationToken cancellationToken)
    {
        RepositoryWorktreeLocation[] locations = await GitWorktreeReader.LocationsAsync(checkout, cancellationToken).ConfigureAwait(false);
        if (RepositoryWorktreeLocation.Resolve(locations, worktreeId) is not { CanForget: true } location
            || WorkspacePath.Comparer.Equals(checkout.Path, location.Path))
        {
            throw new WorkspaceWorktreeException(Unavailable);
        }

        string metadata = Path.Join(checkout.Path, ".git");
        string worktreeMarker = Path.Join(location.Path, ".git");
        string quarantine = Path.Join(metadata, $"epic-forgotten-worktree-{Guid.NewGuid():N}");
        try
        {
            string admin = FindRegistration(checkout.Path, metadata, worktreeMarker);
            var identity = DirectoryIdentity.Read(admin);
            RequireStale(checkout.Path, admin, identity, worktreeMarker);
            string fingerprint = await FingerprintAsync(admin, identity, cancellationToken).ConfigureAwait(false);
            var inspection = new CheckoutDeletionInspection(fingerprint,
                ["The Git registration can still hold staged changes or local commit history."], []);
            if (!approve(inspection))
            {
                return null;
            }

            cancellationToken.ThrowIfCancellationRequested();
            RequireStale(checkout.Path, admin, identity, worktreeMarker);
            // Renaming inside .git removes just this registration without giving Git a path to delete outside the workspace.
            Directory.Move(admin, quarantine);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException)
        {
            throw new WorkspaceWorktreeException("Epic could not verify or remove the missing worktree registration.", error);
        }

        try
        {
            WorkspaceCheckoutFiles.RemoveTree(quarantine);
            return null;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return "The worktree entry was removed, but some of its Git metadata could not be cleaned up.";
        }
    }

    private static string FindRegistration(string checkout, string metadata, string marker)
    {
        string[] matches = Directory.EnumerateDirectories(Path.Join(metadata, "worktrees"))
            .Where(admin => Matches(checkout, admin, marker)).Take(2).ToArray();
        return matches is [var match] ? match : throw new WorkspaceWorktreeException(Unavailable);
    }

    private static bool Matches(string checkout, string admin, string marker)
    {
        string backlink = Path.Join(admin, "gitdir");
        if (!WorkspacePath.IsSafeDescendant(checkout, backlink) || WorkspacePath.Attributes(backlink) is not { } attributes
            || (attributes & (FileAttributes.Directory | FileAttributes.Device)) != 0)
        {
            return false;
        }

        using StreamReader reader = File.OpenText(backlink);
        var buffer = new char[4096];
        int length = reader.ReadBlock(buffer, 0, buffer.Length);
        if (length == 0 || length == buffer.Length)
        {
            return false;
        }

        string target = new string(buffer, 0, length).TrimEnd('\r', '\n');
        return target.Length > 0 && WorkspacePath.Comparer.Equals(Path.GetFullPath(target, admin), marker);
    }

    private static void RequireStale(string checkout, string admin, DirectoryIdentity identity, string marker)
    {
        if (!Matches(checkout, admin, marker) || DirectoryIdentity.Read(admin) != identity
            || WorkspacePath.Attributes(marker) is not null || WorkspacePath.Attributes(Path.Join(admin, "locked")) is not null)
        {
            throw new WorkspaceWorktreeException(Unavailable);
        }
    }

    private static async Task<string> FingerprintAsync(string admin, DirectoryIdentity identity, CancellationToken cancellationToken)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        hash.AppendData(Encoding.UTF8.GetBytes(identity.ToString()));
        var options = new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint, IgnoreInaccessible = false };
        foreach (string file in Directory.EnumerateFiles(admin, "*", options).Order(StringComparer.Ordinal))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!WorkspacePath.IsSafeDescendant(admin, file))
            {
                throw new WorkspaceWorktreeException(Unavailable);
            }

            byte[] name = Encoding.UTF8.GetBytes(Path.GetRelativePath(admin, file));
            hash.AppendData(BitConverter.GetBytes(name.Length));
            hash.AppendData(name);
            await using FileStream stream = File.OpenRead(file);
            hash.AppendData(await SHA256.HashDataAsync(stream, cancellationToken).ConfigureAwait(false));
        }

        return Convert.ToHexStringLower(hash.GetHashAndReset());
    }
}
