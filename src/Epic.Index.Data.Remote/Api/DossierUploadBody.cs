namespace Epic.Index.Data.Remote.Api;

/// <summary>
/// The body of an upload to a dossier. Workspace, index, dossier and upload revision are named by the path.
/// </summary>
/// <remarks>It holds what the person supplied and nothing that the host must decide itself, as <see cref="UploadBody"/> does.</remarks>
internal sealed record DossierUploadBody(Guid? FolderId, string FileName, string? ContentText, string? ContentBase64, string? Title,
    string? ExecutiveSummary);
