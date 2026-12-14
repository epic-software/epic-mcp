using Epic.Index.Domain;

namespace Epic.Index;

/// <summary>
/// Gathers what a storage retains about a new document, has <see cref="DocumentAdmission"/> decide, and stages what it lets in.
/// </summary>
/// <remarks>Every use case that stores a document through a unit of work ends here.</remarks>
internal static class DocumentStager
{
    /// <summary>
    /// Decides whether the index lets a document in, without staging anything.
    /// </summary>
    /// <param name="session">The unit that reads the retained state.</param>
    /// <param name="shortKey">The workspace-relative index key.</param>
    /// <param name="folder">The folder, in the way the caller names it.</param>
    /// <param name="document">The validated metadata.</param>
    /// <param name="digest">The SHA-256 digest of the bytes, as uppercase hexadecimal.</param>
    /// <param name="cancellationToken">Cancels the queries.</param>
    /// <returns>The decision of the rules of the index.</returns>
    internal static async Task<DocumentAdmissionDecision> DecideAsync(IIndexSession session, string shortKey, FolderChoice folder,
        MarkdownDocument document, string digest, CancellationToken cancellationToken)
    {
        IndexEntry? index = await session.Indexes.FindAsync(shortKey, cancellationToken).ConfigureAwait(false);
        if (index is null)
        {
            // An index that is not there holds no folder and no document.
            return DocumentAdmission.Decide(new(null, null, null, FileNameTaken: false), digest, folder);
        }

        RetainedDocument? retained = await session.Documents.FindAsync(shortKey, document.Id.Value, cancellationToken).ConfigureAwait(false);
        Guid? folderId = folder switch
        {
            FolderChoice.ById chosen => await session.Folders.ExistsAsync(shortKey, chosen.FolderId, cancellationToken).ConfigureAwait(false)
                ? chosen.FolderId
                : null,
            FolderChoice.Named named => await session.Folders.FindAsync(shortKey, named.Name, cancellationToken).ConfigureAwait(false)
        };
        bool fileNameTaken = folderId is { } retainedFolder && await session.Documents
            .IsFileNameTakenAsync(retainedFolder, document.OriginalFileName, cancellationToken).ConfigureAwait(false);
        return DocumentAdmission.Decide(new(index, retained, folderId, fileNameTaken), digest, folder);
    }

    /// <summary>
    /// Stages a document with its bytes, when the rules of the index let it in.
    /// </summary>
    /// <param name="session">The unit of a write.</param>
    /// <param name="shortKey">The workspace-relative index key.</param>
    /// <param name="folder">The folder, in the way the caller names it.</param>
    /// <param name="document">The validated metadata, with an ID the caller made or one the document has elsewhere.</param>
    /// <param name="bytes">The original file bytes.</param>
    /// <param name="digest">The SHA-256 digest of the bytes, as uppercase hexadecimal.</param>
    /// <param name="cancellationToken">Cancels the queries.</param>
    /// <returns>That the document is staged, that the index holds it already, or the rule that keeps it out.</returns>
    /// <exception cref="IndexRuleException">The name of a folder that has to be made breaks a rule.</exception>
    internal static async Task<DocumentStaging> StageAsync(IIndexSession session, string shortKey, FolderChoice folder,
        MarkdownDocument document, byte[] bytes, string digest, CancellationToken cancellationToken)
    {
        return await DecideAsync(session, shortKey, folder, document, digest, cancellationToken).ConfigureAwait(false) switch
        {
            DocumentAdmissionDecision.Refused refused => new DocumentStaging.Refused(refused.Reason),
            DocumentAdmissionDecision.AlreadyThere there => new DocumentStaging.AlreadyThere(there.Document),
            DocumentAdmissionDecision.Admit admit => Stage(admit)
        };

        DocumentStaging.Staged Stage(DocumentAdmissionDecision.Admit admit)
        {
            Guid folderId = admit.FolderId ?? Make(session, admit.Index.ShortKey, (FolderChoice.Named)folder);
            return new(session.Documents.Add(admit.Index.ShortKey, folderId, document, digest, bytes));
        }
    }

    // The folder is admitted as one that is made on its own, and commits with its first document.
    private static Guid Make(IIndexSession session, string shortKey, FolderChoice.Named named)
    {
        var added = Folder.Admit(named.Name);
        session.Folders.Add(shortKey, added);
        return added.Id;
    }
}
