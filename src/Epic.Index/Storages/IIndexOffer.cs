using Epic.Index.Domain;

namespace Epic.Index;

/// <summary>
/// Tells whether a storage offers an operation, for a storage that may not offer them all.
/// </summary>
/// <remarks>
/// A host states which operations it offers. A caller that pays for a write before it sends it, such as a tool with a
/// budget for writes to the host, asks this first, so a write that could never be carried out costs nothing. The
/// operations check it themselves as well. The local storage offers every operation and does not implement this.
/// </remarks>
public interface IIndexOffer
{
    /// <summary>
    /// Names what a refusal is about when the storage does not offer the operation, as the member of the
    /// <see cref="IndexRuleException"/>. A caller that stops asking after such a refusal goes by this name and never
    /// by the words of the message.
    /// </summary>
    const string RefusedMember = "operation";

    /// <summary>
    /// Lets an operation through that the storage offers.
    /// </summary>
    /// <param name="operation">The name of the operation, one of <see cref="IndexContractOperations"/>.</param>
    /// <param name="cancellationToken">Cancels the question.</param>
    /// <returns>A task that completes when the storage offers the operation.</returns>
    /// <exception cref="IndexRuleException">
    /// The storage does not offer the operation. The member of the exception is <see cref="RefusedMember"/>.
    /// </exception>
    /// <exception cref="IndexStorageException">The storage could not be asked.</exception>
    Task RequireAsync(string operation, CancellationToken cancellationToken);

    /// <summary>
    /// Tells whether the request that admits a document fits in what the storage takes.
    /// </summary>
    /// <remarks>
    /// It is asked before a run that writes, so that the person learns of a document that can never arrive before the
    /// index and the folders are made for it. The storage still decides when the document is sent. A dossier is not
    /// measured: one that is too large is left when it is sent.
    /// </remarks>
    /// <param name="document">The document. Its content is not looked at, so it can be empty.</param>
    /// <param name="size">The size of its content, in bytes.</param>
    /// <param name="cancellationToken">Cancels the question.</param>
    /// <returns><see langword="true"/> when it fits, and also when the storage does not say how much it takes.</returns>
    /// <exception cref="IndexStorageException">The storage could not be asked.</exception>
    Task<bool> HasRoomForAsync(AdmitDocumentCommand document, long size, CancellationToken cancellationToken);
}
