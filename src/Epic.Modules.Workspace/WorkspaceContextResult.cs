using System.ComponentModel;
using System.Text.Json.Serialization;
using Epic.Workspace;

namespace Epic.Modules.Workspace;

/// <summary>
/// Declares what workspace_context_resolve and workspace_context_unlink return: the workspace the context opens.
/// </summary>
/// <param name="WorkspaceId">The workspace the context opens.</param>
/// <param name="Source">Which link selected it.</param>
/// <param name="Context">The context the selection was resolved for.</param>
internal sealed record WorkspaceContextSelectionResult(
    [property: Description("ID of the workspace the chat opens; null when neither the chat nor its project is linked.")] Guid? WorkspaceId,
    [property: Description("Which link selected the workspace: thread for the chat's own link, project for the project default; null when unlinked.")] string? Source,
    [property: Description("Host context the selection was resolved for; null when the call had none.")] HostContext? Context)
{
    /// <summary>
    /// Projects a resolved selection.
    /// </summary>
    /// <param name="selection">The selection Workspace resolved.</param>
    /// <returns>The selection as a result.</returns>
    internal static WorkspaceContextSelectionResult From(WorkspaceContextSelection selection) =>
        new(selection.WorkspaceId, selection.Source, HostContext.From(selection.Context));
}

/// <summary>
/// Declares what the link tools return: the workspace the context opens after the call, and whether the link waits for consent.
/// </summary>
/// <param name="WorkspaceId">The workspace the context opens after the call.</param>
/// <param name="Source">Which link selects it.</param>
/// <param name="Context">The context of the call.</param>
/// <param name="RequiresConfirmation">True when nothing was linked because the person must agree first.</param>
/// <param name="RequestedWorkspaceId">The workspace the call asked to link, while it waits for consent.</param>
internal sealed record WorkspaceContextLinkResult(
    [property: Description("ID of the workspace the chat opens after this call; null when neither the chat nor its project is linked.")] Guid? WorkspaceId,
    [property: Description("Which link selects the workspace: thread for the chat's own link, project for the project default; null when unlinked.")] string? Source,
    [property: Description("Host context of the call.")] HostContext Context,
    [property: Description("True when nothing was linked because the installation asks before linking and the person has not agreed yet.")] bool RequiresConfirmation = false,
    [property: Description("ID of the workspace the call asked to link while it waits for consent; null when the link was made.")] Guid? RequestedWorkspaceId = null)
{
    /// <summary>
    /// Projects the selection after a link, or the unchanged selection while the link waits for consent.
    /// </summary>
    /// <param name="selection">The selection after the call.</param>
    /// <param name="context">The context of the call.</param>
    /// <param name="requestedWorkspaceId">The workspace that waits for consent, or null when the link was made.</param>
    /// <returns>The selection as a result.</returns>
    internal static WorkspaceContextLinkResult From(WorkspaceContextSelection selection, WorkspaceContextInput context, Guid? requestedWorkspaceId = null) =>
        new(selection.WorkspaceId, selection.Source, HostContext.From(context)!, requestedWorkspaceId is not null, requestedWorkspaceId);
}

/// <summary>
/// Names which link a call reads or changes; the wire names are lower case.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter<ContextScope>))]
internal enum ContextScope
{
    /// <summary>
    /// The current chat's own link, which overrides the project default.
    /// </summary>
    [JsonStringEnumMemberName("thread")]
    Thread,

    /// <summary>
    /// The project default that chats without their own link inherit.
    /// </summary>
    [JsonStringEnumMemberName("project")]
    Project
}
