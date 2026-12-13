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
    /// Lets an operation through that the storage offers.
    /// </summary>
    /// <param name="operation">The name of the operation, one of <see cref="IndexContractOperations"/>.</param>
    /// <param name="cancellationToken">Cancels the question.</param>
    /// <returns>A task that completes when the storage offers the operation.</returns>
    /// <exception cref="IndexRuleException">The storage does not offer the operation.</exception>
    /// <exception cref="IndexStorageException">The storage could not be asked.</exception>
    Task RequireAsync(string operation, CancellationToken cancellationToken);
}
