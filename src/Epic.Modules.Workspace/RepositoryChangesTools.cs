using Epic.Workspace;
using System.ComponentModel;
using System.Text.Json;
using Epic.Mcp;
using ModelContextProtocol.Extensions.Apps;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace Epic.Modules.Workspace;

/// <summary>
/// Exposes local repository diffs to the Workspace app.
/// </summary>
[McpServerToolType]
internal sealed class RepositoryChangesTools(RepositoryChanges changes, ICapabilityAuthorization authorization)
{
    /// <summary>
    /// Keeps tool discovery and registration aligned for file lists.
    /// </summary>
    internal const string ListName = "repository_changes_list";

    /// <summary>
    /// Keeps tool discovery and registration aligned for file patches.
    /// </summary>
    internal const string PatchName = "repository_changes_patch";

    /// <summary>
    /// Declares the local commit search alongside the comparison tools.
    /// </summary>
    internal const string CommitsName = "repository_commits_list";

    /// <summary>
    /// Returns the files in one comparison without including source lines.
    /// </summary>
    [McpServerTool(Name = ListName, ReadOnly = true, Destructive = false)]
    [Description("Lists files in the selected repository checkout. Comparison is workingTree, againstMain, previousCommit or againstCommit. Pass commit for againstCommit.")]
    [McpAppUi(ResourceUri = WorkspaceModule.AppUri, Visibility = [McpUiToolVisibility.App])]
    public Task<CallToolResult> List(Guid workspaceId, Guid repositoryId, string comparison, CancellationToken cancellationToken, string? commit = null) =>
        Read(() => changes.ListAsync(workspaceId, repositoryId, comparison, commit, cancellationToken));

    /// <summary>
    /// Reads one file from the layer and endpoints selected in the list.
    /// </summary>
    [McpServerTool(Name = PatchName, ReadOnly = true, Destructive = false)]
    [Description("Reads a file patch. Pass the layer, path, comparison, commit, headCommit and baseCommit values from the list.")]
    [McpAppUi(ResourceUri = WorkspaceModule.AppUri, Visibility = [McpUiToolVisibility.App])]
    public Task<CallToolResult> Patch(Guid workspaceId, Guid repositoryId, string layer, string path,
        string? headCommit, string? baseCommit, string comparison, CancellationToken cancellationToken, string? commit = null) =>
        Read(() => changes.PatchAsync(workspaceId, repositoryId, layer, path, headCommit, baseCommit, comparison, commit, cancellationToken));

    /// <summary>
    /// Suggests commits by message or SHA from locally available history.
    /// </summary>
    [McpServerTool(Name = CommitsName, ReadOnly = true, Destructive = false)]
    [Description("Lists up to 40 local commits. Query matches commit messages or an available commit SHA.")]
    [McpAppUi(ResourceUri = WorkspaceModule.AppUri, Visibility = [McpUiToolVisibility.App])]
    public Task<CallToolResult> Commits(Guid workspaceId, Guid repositoryId, CancellationToken cancellationToken, string? query = null) =>
        Read(() => changes.CommitsAsync(workspaceId, repositoryId, query, cancellationToken));

    private async Task<CallToolResult> Read<T>(Func<Task<T>> read)
    {
        try
        {
            authorization.Demand("workspace.read");
            return new() { StructuredContent = JsonSerializer.SerializeToElement(await read(), ModuleContract.Json), Content = [] };
        }
        catch (RepositoryChangesException error) { return Error(error.Message); }
        catch (UnauthorizedAccessException) { return Error("Repository read access is not authorized."); }
    }

    private static CallToolResult Error(string message) =>
        new() { IsError = true, Content = [new TextContentBlock { Text = message }] };
}
