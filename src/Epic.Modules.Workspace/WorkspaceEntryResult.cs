using System.ComponentModel;
using System.Diagnostics.CodeAnalysis;
using System.Text.Json.Serialization;
using Epic.Workspace;

namespace Epic.Modules.Workspace;

/// <summary>
/// Declares what epic_open returns: the views this host enables, the one that opens, and what that view needs.
/// </summary>
/// <param name="EnabledModules">Views this host enables, in switcher order.</param>
/// <param name="Module">The view that opens, or null when no view is enabled.</param>
/// <param name="WorkspaceEntry">The Workspace entry when the Workspace view opens.</param>
/// <param name="WorkspaceError">Why Workspace could not open when the launcher falls back to another view.</param>
/// <param name="WorkspaceContext">Host context the view keeps for a later switch to Workspace.</param>
/// <param name="WorkspaceId">Workspace selected for the opening when it starts outside Workspace.</param>
/// <param name="Workspaces">Workspaces visible to the caller.</param>
/// <param name="SelectionSource">How the launch selected its workspace.</param>
/// <param name="CatalogError">Why the catalog could not be read.</param>
/// <param name="ReviewsAvailable">Whether the host can read Reviews.</param>
/// <param name="CanLinkWorkspaces">Whether the caller may link a workspace.</param>
/// <param name="IndexConnected">Whether Index offers the indexes on a host next to the local indexes.</param>
/// <param name="IndexSummariesAvailable">Whether the local storage serves document summaries.</param>
internal sealed record EpicOpenResult(
    [property: Description("Views this Epic host enables, from workspace, index, designer and backlog.")] IReadOnlyList<string> EnabledModules,
    [property: Description("The view that opens: workspace, index, designer or backlog; null when no view is enabled.")] string? Module,
    [property: Description("What the Workspace view opens when module is workspace; null for the other views.")] WorkspaceTools.WorkspaceEntryPayload? WorkspaceEntry = null,
    [property: Description("Why Workspace could not open, when the view opens anyway so the person can switch to another module; null otherwise.")] string? WorkspaceError = null,
    [property: Description("Host context the view keeps for a later switch to Workspace; null when there is none.")] HostContext? WorkspaceContext = null,
    [property: Description("Workspace selected for this opening, or null when the view has no active workspace.")] Guid? WorkspaceId = null,
    IReadOnlyList<WorkspaceTools.WorkspaceLaunchIdentity>? Workspaces = null,
    [property: Description(WorkspaceTools.SelectionSourceDescription)] string? SelectionSource = null,
    string? CatalogError = null,
    bool ReviewsAvailable = false,
    bool CanLinkWorkspaces = false,
    [property: Description("True when this installation is connected to a host: Index then has connected indexes on the host and local indexes on this PC, and an Index tool picks one with its storage argument.")] bool IndexConnected = false,
    [property: Description("True when this installation offers document summaries for its local indexes.")] bool IndexSummariesAvailable = false);

/// <summary>
/// Describes one registered workspace with its repositories.
/// </summary>
/// <param name="Id">Stable workspace identity.</param>
/// <param name="Code">Short code of the workspace.</param>
/// <param name="Name">Display name of the workspace.</param>
/// <param name="Repositories">Repositories registered in the workspace.</param>
internal sealed record EntryWorkspace(
    [property: Description("Workspace ID. Pass it as workspaceId to tools that take one.")] Guid Id,
    [property: Description("Short code of the workspace.")] string Code,
    [property: Description("Display name of the workspace.")] string Name,
    [property: Description("Repositories registered in this workspace.")] IReadOnlyList<EntryRepository> Repositories)
{
    /// <summary>
    /// Projects a registered workspace, or null for none.
    /// </summary>
    /// <param name="workspace">The registered workspace, or null.</param>
    /// <returns>The projected workspace, or null when <paramref name="workspace"/> is null.</returns>
    [return: NotNullIfNotNull(nameof(workspace))]
    internal static EntryWorkspace? From(RegisteredWorkspace? workspace) => workspace is null ? null
        : new(workspace.Id, workspace.Code, workspace.Name, [.. workspace.Repositories.Select(repository => new EntryRepository(repository.Id, repository.Name, repository.ShortKey))]);
}

/// <summary>
/// Describes one repository registered in a workspace.
/// </summary>
/// <param name="Id">Stable repository identity.</param>
/// <param name="Name">Display name of the repository.</param>
/// <param name="ShortKey">Short key of the repository within its workspace.</param>
internal sealed record EntryRepository(
    [property: Description("Repository ID. Pass it as repositoryId to tools that take one.")] Guid Id,
    [property: Description("Display name of the repository.")] string Name,
    [property: Description("Short key of the repository within its workspace.")] string ShortKey);

/// <summary>
/// Declares what workspace_browse_folders returns: one folder and its immediate child folders.
/// </summary>
/// <param name="Path">Absolute path of the listed folder.</param>
/// <param name="Parent">Absolute path of the parent folder.</param>
/// <param name="Folders">Immediate child folders.</param>
/// <param name="Truncated">True when the listing was capped.</param>
internal sealed record FolderListingResult(
    [property: Description("Absolute path of the listed folder on the Epic host.")] string Path,
    [property: Description("Absolute path of the parent folder; null at a filesystem root.")] string? Parent,
    [property: Description("Immediate child folders in name order.")] IReadOnlyList<FolderEntry> Folders,
    [property: Description("True when the host capped the listing and more child folders exist.")] bool Truncated)
{
    /// <summary>
    /// Projects a folder listing.
    /// </summary>
    /// <param name="listing">The listing the filesystem port returned.</param>
    /// <returns>The listing as the setup view reads it.</returns>
    internal static FolderListingResult From(RepositoryFolderListing listing) =>
        new(listing.Path, listing.Parent, [.. listing.Folders.Select(folder => new FolderEntry(folder.Name, folder.Path))], listing.Truncated);
}

/// <summary>
/// Describes one child folder the setup view can open or select.
/// </summary>
/// <param name="Name">Folder name.</param>
/// <param name="Path">Absolute path of the folder.</param>
internal sealed record FolderEntry(
    [property: Description("Name of the folder.")] string Name,
    [property: Description("Absolute path of the folder; pass it as path to browse into it or as a repository path to register it.")] string Path);

/// <summary>
/// Carries the stable host identities of the current chat and project, as a caller passes them and as results echo them.
/// </summary>
/// <param name="Authority">Provider and account namespace of the IDs.</param>
/// <param name="ThreadId">Stable ID of the current chat thread.</param>
/// <param name="ProjectId">Stable ID of the project that contains the thread.</param>
internal sealed record HostContext(
    [property: Description("Provider and account namespace the IDs belong to, for example the client's name and the account. Use the same value for every call from one account.")] string Authority,
    [property: Description("Stable opaque ID of the current chat thread as the host supplies it; omit or pass null when the host has none.")] string? ThreadId = null,
    [property: Description("Stable opaque ID of the project that contains the thread as the host supplies it; omit or pass null when the host has none.")] string? ProjectId = null)
{
    /// <summary>
    /// Converts the argument into the identities Workspace resolves.
    /// </summary>
    /// <returns>The same identities as a Workspace context input.</returns>
    internal WorkspaceContextInput ToInput() => new(Authority, ThreadId, ProjectId);

    /// <summary>
    /// Projects resolved identities for a result, or null for none.
    /// </summary>
    /// <param name="input">The identities Workspace resolved, or null.</param>
    /// <returns>The identities as a result member, or null.</returns>
    internal static HostContext? From(WorkspaceContextInput? input) => input is null ? null : new(input.Authority, input.ThreadId, input.ProjectId);
}

/// <summary>
/// Names the Epic views a caller can ask epic_open for; the wire names are lower case.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter<EpicView>))]
internal enum EpicView
{
    /// <summary>
    /// The Workspace view with repositories, reviews and settings.
    /// </summary>
    [JsonStringEnumMemberName("workspace")]
    Workspace,

    /// <summary>
    /// The Index view with documents and dossiers.
    /// </summary>
    [JsonStringEnumMemberName("index")]
    Index,

    /// <summary>
    /// The Designer view with scenarios.
    /// </summary>
    [JsonStringEnumMemberName("designer")]
    Designer,
    /// <summary>
    /// Future work and milestone reviews.
    /// </summary>
    [JsonStringEnumMemberName("backlog")]
    Backlog
}
