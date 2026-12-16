using Epic.Requests;
using Epic.Workspace.Contracts;

namespace Epic.Modules.Designer;

/// <summary>
/// Says which kind of installation the Designer module is composed in, and so which actions its tools demand.
/// </summary>
/// <remarks>
/// On a PC, standalone or connected, a Designer tool demands the workspace action next to the Designer action, as the
/// tools have always done. A shared host limits the workspace by the address a caller gives and grants no workspace
/// action, so a tool there demands the Designer action alone. The module registers one instance.
/// </remarks>
/// <param name="Kind">The kind of installation.</param>
public sealed record DesignerInstallation(InstallationKind Kind)
{
    /// <summary>
    /// Answers the actions a read or a write demands in this installation.
    /// </summary>
    /// <param name="writes"><see langword="true"/> for a write, <see langword="false"/> for a read.</param>
    /// <returns>A new array with the actions, in the order they are demanded.</returns>
    /// <exception cref="InvalidOperationException"><see cref="Kind"/> is not a kind this record knows.</exception>
    public string[] Demands(bool writes) => Kind switch
    {
        InstallationKind.Standalone or InstallationKind.Connected => writes
            ? [WorkspaceActions.Write, DesignerActions.Write]
            : [WorkspaceActions.Read, DesignerActions.Read],
        InstallationKind.Shared => writes ? [DesignerActions.Write] : [DesignerActions.Read],
        _ => throw new InvalidOperationException($"Designer does not know the installation kind '{Kind}'.")
    };
}
