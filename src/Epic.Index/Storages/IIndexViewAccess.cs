namespace Epic.Index;

/// <summary>
/// Gets a view ticket from a storage that lets a page read its Index data itself, for a storage that may issue them.
/// </summary>
/// <remarks>
/// A host can let the page of the Epic app read the indexes of the signed-in person straight from its read-only view
/// surface. The page needs a credential for that, and it never gets the access token of the person: the host issues a
/// short-lived ticket that reads and changes nothing else. The local storage has no such surface and does not
/// implement this.
/// </remarks>
public interface IIndexViewAccess
{
    /// <summary>
    /// Asks the storage for a view ticket of the signed-in person.
    /// </summary>
    /// <remarks>
    /// A storage that does not offer tickets is not asked: that is no failure, and the answer is that there is none.
    /// </remarks>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <returns>The ticket, or <see langword="null"/> when the storage does not offer tickets.</returns>
    /// <exception cref="IndexAccessDeniedException">No sign-in is accepted, or the storage refused the person.</exception>
    /// <exception cref="IndexStorageException">
    /// The storage could not be asked, or gave an answer that is no usable ticket: one of another form, one that has
    /// expired or lasts longer than a ticket may, or one that repeats the access token of the request.
    /// </exception>
    ValueTask<IndexViewTicket?> IssueAsync(CancellationToken cancellationToken);
}
