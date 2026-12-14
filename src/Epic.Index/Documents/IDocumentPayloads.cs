namespace Epic.Index;

/// <summary>
/// Keeps and reads the original bytes of documents, outside every unit of work.
/// </summary>
/// <remarks>
/// A storage may keep the bytes in a service of its own, which can take long to answer. No write of a workspace may
/// wait for that service, so a use case calls this port before its write begins and after its read ended, and never
/// inside either.
/// </remarks>
public interface IDocumentPayloads
{
    /// <summary>
    /// Keeps the bytes of a document before the write that names them begins.
    /// </summary>
    /// <param name="reference">Where the bytes belong and what they must match.</param>
    /// <param name="bytes">The original bytes.</param>
    /// <param name="cancellationToken">Ends the write of the bytes.</param>
    /// <returns>Completion when a later read finds the bytes.</returns>
    /// <exception cref="IndexStorageException">The bytes could not be kept.</exception>
    /// <remarks>
    /// <para>
    /// Keeping the same bytes again changes nothing. The write that follows may be refused or never run, so a storage
    /// can hold bytes that no document names. They must not stand in the way of a later call: a storage keeps bytes by
    /// the whole reference, its digest included, or replaces what no retained document names. Whether a document may
    /// take an identity is decided in the write, on the rows, and never here.
    /// </para>
    /// <para>
    /// A storage that keeps bytes beside the rows of the documents does nothing here: it gets them through
    /// <see cref="IIndexDocumentRepository.Add"/>, in the unit that commits the row.
    /// </para>
    /// </remarks>
    Task KeepAsync(PayloadReference reference, ReadOnlyMemory<byte> bytes, CancellationToken cancellationToken);

    /// <summary>
    /// Reads the bytes of a retained document.
    /// </summary>
    /// <param name="reference">The document and what its bytes must match.</param>
    /// <param name="cancellationToken">Ends the read.</param>
    /// <returns>The bytes as they are kept, or null when none are kept for the document. The caller verifies them.</returns>
    /// <exception cref="IndexStorageException">The bytes could not be read.</exception>
    Task<byte[]?> FindAsync(PayloadReference reference, CancellationToken cancellationToken);
}
