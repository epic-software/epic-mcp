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
    /// Builds the preview from the current registration while it still belongs to the checkout.
    /// </summary>
    internal static async Task<CheckoutDeletionInspection> InspectAsync(GitCheckout checkout, string worktreeId,
        CancellationToken cancellationToken)
    {
        try
        {
            Registration current = await FindRegistrationAsync(checkout, worktreeId, cancellationToken).ConfigureAwait(false);
            string fingerprint = await FingerprintAsync(current.Admin, current.Identity, cancellationToken).ConfigureAwait(false);
            return new(fingerprint, ["The Git registration can still hold staged changes or local commit history."], []);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException)
        {
            throw new WorkspaceWorktreeException("Epic could not verify the missing worktree registration.", error);
        }
    }

    /// <summary>
    /// Detaches only the registration whose staged contents match the approved snapshot.
    /// </summary>
    internal static async Task<MissingWorktreeRemovalStatus> ForgetAsync(GitCheckout checkout, string worktreeId,
        string fingerprint, CancellationToken cancellationToken)
    {
        var journal = new GitWorktreeRemovalJournal(checkout.Path);
        try
        {
            Registration current = await FindRegistrationAsync(checkout, worktreeId, cancellationToken).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            string staged = journal.Stage(current.Admin);
            try
            {
                string stagedFingerprint = await FingerprintAsync(staged, DirectoryIdentity.Read(staged), cancellationToken).ConfigureAwait(false);
                if (!string.Equals(stagedFingerprint, fingerprint, StringComparison.Ordinal))
                {
                    return MissingWorktreeRemovalStatus.Changed;
                }

                RequireStale(checkout.Path, staged, current);
                cancellationToken.ThrowIfCancellationRequested();
                journal.Commit(staged);
            }
            finally
            {
                journal.Restore(staged);
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException)
        {
            throw new WorkspaceWorktreeException("Epic could not verify or remove the missing worktree registration.", error);
        }

        try
        {
            journal.Recover();
            return MissingWorktreeRemovalStatus.Removed;
        }
        catch (WorkspaceWorktreeException)
        {
            return MissingWorktreeRemovalStatus.CleanupPending;
        }
    }

    private static async Task<Registration> FindRegistrationAsync(GitCheckout checkout, string worktreeId, CancellationToken cancellationToken)
    {
        RepositoryWorktreeLocation[] locations = await GitWorktreeReader.LocationsAsync(checkout, cancellationToken).ConfigureAwait(false);
        if (RepositoryWorktreeLocation.Resolve(locations, worktreeId) is not { CanForget: true } location
            || WorkspacePath.Comparer.Equals(checkout.Path, location.Path))
        {
            throw new WorkspaceWorktreeException(Unavailable);
        }

        string marker = Path.Join(location.Path, ".git");
        string[] matches = Directory.EnumerateDirectories(Path.Join(checkout.Path, ".git", "worktrees"))
            .Where(admin => Matches(checkout.Path, admin, admin, marker)).Take(2).ToArray();
        if (matches is not [var match])
        {
            throw new WorkspaceWorktreeException(Unavailable);
        }

        var registration = new Registration(match, marker, DirectoryIdentity.Read(match));
        RequireStale(checkout.Path, match, registration);
        return registration;
    }

    private static bool Matches(string checkout, string admin, string originalAdmin, string marker)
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
        try
        {
            return target.Length > 0 && WorkspacePath.Comparer.Equals(Path.GetFullPath(target, originalAdmin), marker);
        }
        catch (ArgumentException)
        {
            return false;
        }
    }

    private static void RequireStale(string checkout, string admin, Registration registration)
    {
        if (!Matches(checkout, admin, registration.Admin, registration.Marker) || DirectoryIdentity.Read(admin) != registration.Identity
            || WorkspacePath.Attributes(registration.Marker) is not null || WorkspacePath.Attributes(Path.Join(admin, "locked")) is not null)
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

    private sealed record Registration(string Admin, string Marker, DirectoryIdentity Identity);
}
