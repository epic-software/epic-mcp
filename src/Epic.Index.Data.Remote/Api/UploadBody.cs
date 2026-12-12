namespace Epic.Index.Data.Remote.Api;

/// <summary>
/// The body of an upload. Workspace, index and upload ID are named by the path.
/// </summary>
/// <remarks>
/// It holds what the person supplied and nothing that the host must decide itself: not who uploads, not the
/// fingerprint of the content, not a document ID and not a time.
/// </remarks>
internal sealed record UploadBody(Guid FolderId, string FileName, string? ContentText, string? ContentBase64, string? Title, string? Description);
