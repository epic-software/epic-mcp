using System.Collections.Frozen;

namespace Epic.Workspace.Contracts;

/// <summary>
/// Limits a host to the workspaces its operator selected.
/// </summary>
/// <remarks>
/// Immutable after construction and safe for concurrent checks. A workspace ID supplied by a caller
/// is not a boundary, because the caller can name any workspace. This policy comes from the process
/// environment, which a caller of the host cannot change.
/// </remarks>
public sealed class WorkspaceAccess
{
    /// <summary>
    /// Names the process setting that holds the comma-separated workspace IDs.
    /// </summary>
    public const string EnvironmentVariable = "MCP_ALLOWED_WORKSPACES";

    private readonly FrozenSet<Guid>? _allowed;

    private WorkspaceAccess(FrozenSet<Guid>? allowed) => _allowed = allowed;

    /// <summary>
    /// Permits every workspace, which is the behavior when the setting is absent.
    /// </summary>
    /// <value>A shared policy without a workspace list.</value>
    public static WorkspaceAccess Unrestricted { get; } = new(null);

    /// <summary>
    /// Tells adapters with their own unscoped reads whether they must filter by workspace.
    /// </summary>
    /// <value>True when the operator supplied a list, including an empty one.</value>
    public bool IsRestricted => _allowed is not null;

    /// <summary>
    /// Exposes the selected identities so adapters can filter inside their queries.
    /// </summary>
    /// <value>The selected workspace IDs, or null when every workspace is permitted.</value>
    public IReadOnlyCollection<Guid>? Workspaces => _allowed;

    /// <summary>
    /// Reads the policy from the process environment at composition time.
    /// </summary>
    /// <returns>The configured policy, or <see cref="Unrestricted"/> when the setting is absent.</returns>
    /// <exception cref="ArgumentException">The setting contains an entry that is not a workspace ID.</exception>
    public static WorkspaceAccess FromEnvironment() => Parse(Environment.GetEnvironmentVariable(EnvironmentVariable));

    /// <summary>
    /// Admits a complete list or rejects it, so a typing error cannot widen access.
    /// </summary>
    /// <param name="allowedWorkspaces">Comma-separated workspace IDs. Null permits all; empty permits none.</param>
    /// <returns>The policy for the supplied list.</returns>
    /// <exception cref="ArgumentException">An entry is not a GUID or is the empty GUID.</exception>
    public static WorkspaceAccess Parse(string? allowedWorkspaces)
    {
        if (allowedWorkspaces is null)
        {
            return Unrestricted;
        }

        var allowed = new HashSet<Guid>();
        string[] entries = allowedWorkspaces.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        if (entries.Length == 0 && !string.IsNullOrWhiteSpace(allowedWorkspaces))
        {
            throw InvalidWorkspaces();
        }

        foreach (string entry in entries)
        {
            if (!Guid.TryParse(entry, out Guid workspaceId) || workspaceId == Guid.Empty)
            {
                throw InvalidWorkspaces();
            }

            allowed.Add(workspaceId);
        }

        return new(allowed.ToFrozenSet());

        static ArgumentException InvalidWorkspaces() =>
            new(EnvironmentVariable + " must be a comma-separated list of workspace IDs.", nameof(allowedWorkspaces));
    }

    /// <summary>
    /// Creates a policy for an explicit set of workspaces.
    /// </summary>
    /// <param name="workspaces">The only workspaces the host may serve. Empty permits none.</param>
    /// <returns>A restricted policy.</returns>
    public static WorkspaceAccess Only(params Guid[] workspaces)
    {
        ArgumentNullException.ThrowIfNull(workspaces);
        return new(workspaces.ToFrozenSet());
    }

    /// <summary>
    /// Decides whether the host may read or change one workspace.
    /// </summary>
    /// <param name="workspaceId">The workspace identity to check.</param>
    /// <returns>True when no list was supplied or the list contains the workspace.</returns>
    public bool Allows(Guid workspaceId) => _allowed is null || _allowed.Contains(workspaceId);
}
