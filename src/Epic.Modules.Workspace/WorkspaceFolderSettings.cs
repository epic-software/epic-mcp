using System.Text.Json;
using System.Text.Json.Nodes;
using Epic.Configuration;
using Epic.Workspace;
using Epic.Workspace.Contracts;
using Epic.Workspace.Domain;

namespace Epic.Modules.Workspace;

/// <summary>
/// Shows the folder of a workspace as a settings page.
/// </summary>
/// <remarks>
/// The settings system is only the surface. Nothing is kept in the settings tables: reading and saving go
/// to the folder use case, and the value lives on the workspace. The use case and its storage refuse a
/// workspace outside the host's workspace limit.
/// </remarks>
internal sealed class WorkspaceFolderSettings(WorkspaceFolders folders) : IWorkspaceConfigurationOwner
{
    /// <summary>
    /// Identifies the page among the settings pages of both scopes.
    /// </summary>
    internal const string OwnerId = "workspace.folder";

    private const string Folder = "folder";
    private const string State = "state";

    /// <inheritdoc/>
    public ConfigurationSpec DescribePage() => new(OwnerId, "Workspace folder", WorkspaceActions.Read, WorkspaceActions.Write, [
        new(Folder, "Folder for the repositories and worktrees of this workspace", "folder", MaximumLength: WorkspaceLayout.MaxFolderLength),
        new(State, "Folder state", "status", ReadOnly: true)
    ], ConfigurationScopes.Workspace);

    /// <inheritdoc/>
    /// <exception cref="WorkspaceSetupException">The workspace is unknown or outside the host's workspace limit.</exception>
    public ValueTask<JsonElement> GetValuesAsync(Guid workspaceId, CancellationToken cancellationToken) =>
        ValueTask.FromResult(ToValues(folders.Read(workspaceId, cancellationToken)
            ?? throw new WorkspaceSetupException("This workspace is not available on this Epic host.")));

    /// <inheritdoc/>
    /// <exception cref="ConfigurationRequestException">
    /// <paramref name="values"/> is no object with a folder that is text or null. The settings tool shows the
    /// message of this exception to the user, so it names no parameter.
    /// </exception>
    /// <exception cref="WorkspaceSetupException">The folder use case refuses the folder. Nothing is stored.</exception>
    public ValueTask<JsonElement> SaveValuesAsync(Guid workspaceId, JsonElement values, CancellationToken cancellationToken)
    {
        if (values.ValueKind != JsonValueKind.Object
            || !values.TryGetProperty(Folder, out JsonElement folder)
            || folder.ValueKind is not (JsonValueKind.String or JsonValueKind.Null))
        {
            throw new ConfigurationRequestException("Provide the folder as text, or as null to clear it.");
        }

        return ValueTask.FromResult(ToValues(folders.Save(workspaceId, folder.GetString(), cancellationToken)));
    }

    /// <summary>
    /// Writes the values the page shows, in the names of its fields.
    /// </summary>
    private static JsonElement ToValues(WorkspaceFolderStatus status) => JsonSerializer.SerializeToElement(new JsonObject
    {
        [Folder] = status.Folder,
        [State] = status.State switch
        {
            WorkspaceFolderState.None => "Not set",
            WorkspaceFolderState.Ready => "Ready",
            WorkspaceFolderState.Missing => "Missing",
            _ => "Invalid"
        }
    });
}
