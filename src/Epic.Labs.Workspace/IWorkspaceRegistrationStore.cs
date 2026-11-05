using Epic.Domain.Labs;

namespace Epic.Labs.Workspace;

/// <summary>
/// Keeps workspace setup independent of the catalog's storage provider.
/// </summary>
internal interface IWorkspaceRegistrationStore
{
    /// <summary>
    /// Distinguishes first-time setup from an additional workspace draft.
    /// </summary>
    bool HasWorkspaces();

    /// <summary>
    /// Identifies the navigation scope only when one registration is unambiguous.
    /// </summary>
    RegisteredWorkspace? ReadSingleWorkspace();

    /// <summary>
    /// Commits the aggregate and checkout paths together and reconciles an identical retry.
    /// </summary>
    bool TryRegister(Epic.Domain.Labs.Workspace workspace, IReadOnlyDictionary<Guid, (string Path, string? ShortName)> checkouts, CancellationToken cancellationToken);
}

/// <summary>
/// Keeps navigation labels tied to the persisted workspace identity.
/// </summary>
internal sealed record RegisteredWorkspace(Guid Id, string Code, string Name);
