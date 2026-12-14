namespace Epic.Index.Data.Remote.Api;

/// <summary>
/// The body of a document that a host takes under its ID. Workspace, index and document ID are named by the path.
/// </summary>
/// <remarks>
/// The folder is named and not identified, because each storage keeps folder IDs of its own. The digest of the content
/// is not sent: the host computes it.
/// </remarks>
internal sealed record AdmitDocumentBody(string Folder, string FileName, string? Title, string? Description, string ContentBase64)
{
    /// <summary>
    /// Makes the body of a command.
    /// </summary>
    /// <param name="command">The command.</param>
    /// <returns>The values that the path does not name.</returns>
    internal static AdmitDocumentBody Of(AdmitDocumentCommand command) =>
        new(command.Folder, command.FileName, command.Title, command.Description, command.ContentBase64);
}
