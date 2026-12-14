namespace Epic.Index.Lists;

/// <summary>
/// Reads a part of one list of the Index operations from the storage, in the order of the keys of the storage.
/// </summary>
/// <remarks>
/// <see cref="IndexListPages"/> asks a reader only for the entries that one page needs. It does not sort what a
/// reader returns and does not know the order of the keys: the order is the reader's, and it is the same for every
/// call.
/// </remarks>
/// <typeparam name="TKey">The key of an entry as a nullable type, so that <see langword="null"/> names the start of the list.</typeparam>
/// <typeparam name="TEntry">An entry of the list.</typeparam>
/// <param name="after">
/// The key behind which the entries start, or <see langword="null"/> for the first entries of the list. No entry needs
/// to have this key.
/// </param>
/// <param name="count">
/// The most entries to return, at least 1. A reader answers any such count; <see cref="IndexListPages"/> never asks for
/// fewer than 2.
/// </param>
/// <param name="cancellationToken">Cancels the read.</param>
/// <returns>
/// At most <paramref name="count"/> entries: those that follow the key <paramref name="after"/> in the order of the keys
/// of the storage. An answer with fewer than <paramref name="count"/> entries says that the list ends there.
/// </returns>
public delegate Task<IReadOnlyList<TEntry>> IndexListReader<TKey, TEntry>(TKey after, int count, CancellationToken cancellationToken);
