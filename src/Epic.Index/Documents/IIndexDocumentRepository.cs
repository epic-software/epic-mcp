using Epic.Index.Domain;

namespace Epic.Index;

/// <summary>
/// Queries retained documents and upload receipts without staging changes.
/// </summary>
/// <remarks>A document never changes after it is kept, and nothing removes one.</remarks>
public interface IIndexDocumentQueries
{
    /// <summary>
    /// Finds the document of an index under an identity.
    /// </summary>
    /// <param name="shortKey">The workspace-relative index key.</param>
    /// <param name="documentId">The document identity within the index.</param>
    /// <param name="cancellationToken">Cancels the query.</param>
    /// <returns>The document with the digest of its bytes, or null when the index holds none under that identity.</returns>
    Task<RetainedDocument?> FindAsync(string shortKey, string documentId, CancellationToken cancellationToken);

    /// <summary>
    /// Tells whether a folder already holds a document under a filename, compared as <see cref="IndexNameKey"/> writes it.
    /// </summary>
    /// <param name="folderId">The identity of the folder.</param>
    /// <param name="fileName">The filename a new document asks for.</param>
    /// <param name="cancellationToken">Cancels the query.</param>
    /// <returns>True when the filename is in use in that folder.</returns>
    Task<bool> IsFileNameTakenAsync(Guid folderId, string fileName, CancellationToken cancellationToken);

    /// <summary>
    /// Lists the documents of an index by title, without their bytes.
    /// </summary>
    /// <param name="shortKey">The workspace-relative index key.</param>
    /// <param name="cancellationToken">Cancels the query.</param>
    /// <returns>The documents in title order, then by identity.</returns>
    Task<IReadOnlyList<IndexDocument>> ListAsync(string shortKey, CancellationToken cancellationToken);

    /// <summary>
    /// Lists a bounded number of the documents of an index behind a document identity, in the order of the identities,
    /// without their bytes.
    /// </summary>
    /// <param name="shortKey">The workspace-relative index key.</param>
    /// <param name="after">The identity the list starts behind, or null to start at the first document.</param>
    /// <param name="count">The most documents to list, at least 1.</param>
    /// <param name="cancellationToken">Cancels the query.</param>
    /// <returns>The documents whose identity follows <paramref name="after"/>, at most <paramref name="count"/>.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="count"/> is less than 1.</exception>
    /// <remarks>
    /// It pages as <see cref="IIndexFolderQueries.ListAsync(string, Guid?, int, CancellationToken)"/> states. The list
    /// by title, <see cref="ListAsync(string, CancellationToken)"/>, stays for a reader that wants the whole list.
    /// </remarks>
    Task<IReadOnlyList<IndexDocument>> ListAsync(string shortKey, string? after, int count, CancellationToken cancellationToken);

    /// <summary>
    /// Reads what a dossier tells of the documents it names, without their bytes.
    /// </summary>
    /// <param name="shortKey">The workspace-relative index key.</param>
    /// <param name="documentIds">Distinct document identities.</param>
    /// <param name="cancellationToken">Cancels the query.</param>
    /// <returns>One entry for each identity the index holds, in no stated order.</returns>
    Task<DossierSource[]> ForDossierAsync(string shortKey, IReadOnlyCollection<string> documentIds, CancellationToken cancellationToken);

    /// <summary>
    /// Finds the receipt of a committed upload by the identity its caller gave it.
    /// </summary>
    /// <param name="uploadId">The identity of the upload.</param>
    /// <param name="cancellationToken">Cancels the query.</param>
    /// <returns>What is retained of the upload, or null when none was committed under that identity.</returns>
    Task<RetainedUpload?> FindReceiptAsync(Guid uploadId, CancellationToken cancellationToken);
}

/// <summary>
/// Stages documents and their receipts in the same transaction.
/// </summary>
public interface IIndexDocumentRepository : IIndexDocumentQueries
{
    /// <summary>
    /// Stages a new document.
    /// </summary>
    /// <param name="shortKey">The workspace-relative key of the index, as the index holds it.</param>
    /// <param name="folderId">The folder that gets the document. It is retained or staged in this unit.</param>
    /// <param name="document">The admitted metadata. Its identity and its filename are free in this unit.</param>
    /// <param name="digest">The SHA-256 digest of the bytes, as uppercase hexadecimal.</param>
    /// <param name="bytes">
    /// The original bytes. A storage that keeps bytes beside the rows stages them here. One that keeps them in a
    /// service of its own was given them through <see cref="IDocumentPayloads.KeepAsync"/> before the unit began.
    /// </param>
    /// <returns>The document as callers see it.</returns>
    IndexDocument Add(string shortKey, Guid folderId, MarkdownDocument document, string digest, ReadOnlyMemory<byte> bytes);

    /// <summary>
    /// Stages the receipt of an upload that this unit commits.
    /// </summary>
    /// <param name="receipt">The receipt the caller gets.</param>
    /// <param name="requestHash">The hash of the request, by which a repeat is told from another request.</param>
    void AddReceipt(UploadReceipt receipt, string requestHash);
}
