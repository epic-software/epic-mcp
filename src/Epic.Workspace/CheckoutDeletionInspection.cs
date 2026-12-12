using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Epic.Workspace;

/// <summary>
/// Carries the observed checkout state that a caller must confirm before deleting it.
/// </summary>
/// <param name="Fingerprint">Digest of the registered targets, local content and Git references.</param>
/// <param name="LocalWork">Descriptions of local changes, commits or stashes the operation would remove.</param>
/// <param name="OutsideWorktrees">Safe labels for registrations whose Git metadata the operation would remove.</param>
public sealed record CheckoutDeletionInspection(string Fingerprint, string[] LocalWork, string[] OutsideWorktrees)
{
    /// <summary>
    /// Carries the directory identities verified during inspection by local path.
    /// </summary>
    public IReadOnlyDictionary<string, string> Directories { get; init; } = new Dictionary<string, string>();

    /// <summary>
    /// Identifies each path's approved content and Git state independently of other worktrees.
    /// </summary>
    public IReadOnlyDictionary<string, string> PathFingerprints { get; init; } = new Dictionary<string, string>();

    internal string? ConfirmationRequired(Guid workspaceId, Guid repositoryId, string? worktreeId, string? confirmation)
    {
        if (LocalWork is [] && OutsideWorktrees is [] && confirmation is null)
        {
            return null;
        }

        string receipt = Receipt(workspaceId, repositoryId, worktreeId);
        return string.Equals(receipt, confirmation, StringComparison.Ordinal) ? null : receipt;
    }

    internal string Receipt(Guid workspaceId, Guid repositoryId, string? worktreeId) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(
            JsonSerializer.Serialize(new { workspaceId, repositoryId, worktreeId, Fingerprint }))));
}
