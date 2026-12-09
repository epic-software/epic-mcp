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
    private const string LocalMetadata = "The Git registration can still hold staged changes or local commit history.";

    /// <summary>
    /// Builds the preview from the current registration while it still belongs to the checkout.
    /// </summary>
    internal static async Task<CheckoutDeletionInspection> InspectAsync(GitCheckout checkout, string worktreeId,
        CancellationToken cancellationToken)
    {
        try
        {
            Registration current = await FindRegistrationAsync(checkout, worktreeId, cancellationToken).ConfigureAwait(false);
            return await InspectRegistrationAsync(checkout, current.Admin, current.Identity, cancellationToken).ConfigureAwait(false);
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
                CheckoutDeletionInspection inspection = await InspectRegistrationAsync(checkout, staged, DirectoryIdentity.Read(staged),
                    cancellationToken).ConfigureAwait(false);
                if (!string.Equals(inspection.Fingerprint, fingerprint, StringComparison.Ordinal))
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

    private static async Task<CheckoutDeletionInspection> InspectRegistrationAsync(GitCheckout checkout, string admin, DirectoryIdentity identity,
        CancellationToken cancellationToken)
    {
        string? endangeredHead = await UnreferencedHeadAsync(checkout, admin, cancellationToken).ConfigureAwait(false);
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        hash.AppendData(Encoding.UTF8.GetBytes(identity.ToString()));
        // The reachability warning can change even when no registration file changes.
        hash.AppendData([endangeredHead is null ? (byte)0 : (byte)1]);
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

        string[] localWork = endangeredHead is null ? [LocalMetadata]
            : [$"Detached commit {endangeredHead} has no surviving branch, remote-tracking branch or tag. Removing this entry may make it unreachable.", LocalMetadata];
        return new(Convert.ToHexStringLower(hash.GetHashAndReset()), localWork, []);
    }

    private static async Task<string?> UnreferencedHeadAsync(GitCheckout checkout, string admin, CancellationToken cancellationToken)
    {
        string path = Path.Join(admin, "HEAD");
        if (!WorkspacePath.IsSafeDescendant(admin, path))
        {
            throw new WorkspaceWorktreeException(Unavailable);
        }

        using StreamReader reader = File.OpenText(path);
        var buffer = new char[128];
        int length = await reader.ReadBlockAsync(buffer, cancellationToken).ConfigureAwait(false);
        string head = new string(buffer, 0, length).TrimEnd('\r', '\n');
        if (length == buffer.Length || !GitObjectId.TryParse(head, out GitObjectId? objectId))
        {
            return null;
        }

        string? commit = await GitRevision.CommitAsync(checkout, objectId.Value, cancellationToken).ConfigureAwait(false);
        return commit is not null && !await GitWorktreeReader.HasSurvivingRefAsync(checkout, commit, cancellationToken).ConfigureAwait(false)
            ? commit : null;
    }

    private sealed record Registration(string Admin, string Marker, DirectoryIdentity Identity);
}
