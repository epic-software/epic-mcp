namespace Epic.Designer.Requests;

/// <summary>
/// The fields of a request that unlinks a work item. The target names what it is unlinked from.
/// </summary>
/// <param name="ReferenceId">Reference ID of the link (a UUID).</param>
/// <param name="Reason">Why the link goes, for the receipt.</param>
public sealed record UnlinkWorkItemInput(string ReferenceId, string? Reason = null);
