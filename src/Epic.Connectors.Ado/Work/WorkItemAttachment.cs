namespace Epic.Connectors.Ado.Work;

/// <summary>
/// One file attached to a work item.
/// </summary>
/// <param name="Id">The id of the attachment.</param>
/// <param name="Name">The file name.</param>
/// <param name="Url">The address of the content.</param>
internal sealed record WorkItemAttachment(Guid Id, string Name, Uri Url);
