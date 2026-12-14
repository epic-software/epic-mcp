namespace Epic.UnitTests.IndexPaging;

/// <summary>
/// A list of a storage in memory, read in parts as an <see cref="Epic.Index.Lists.IndexListReader{TKey, TEntry}"/>,
/// that records every read.
/// </summary>
/// <typeparam name="TKey">The key of an entry as a nullable type.</typeparam>
/// <typeparam name="TEntry">An entry of the list.</typeparam>
/// <param name="entries">The entries, in the order of their keys.</param>
/// <param name="key">The key of an entry.</param>
/// <param name="order">The order of the keys, in which <see langword="null"/> comes before every key.</param>
internal sealed class StoredList<TKey, TEntry>(IReadOnlyList<TEntry> entries, Func<TEntry, TKey> key, IComparer<TKey> order)
{
    /// <summary>
    /// Gets every read so far: the key it started behind, the count it asked for and the entries it returned.
    /// </summary>
    public List<(TKey After, int Count, int Returned)> Calls { get; } = [];

    /// <summary>
    /// Returns at most <paramref name="count"/> entries whose key follows <paramref name="after"/>.
    /// </summary>
    /// <param name="after">The key behind which the entries start, or <see langword="null"/> for the first entries.</param>
    /// <param name="count">The most entries to return.</param>
    /// <param name="cancellationToken">Refuses the read when it is cancelled.</param>
    /// <returns>The entries.</returns>
    public Task<IReadOnlyList<TEntry>> ReadAsync(TKey after, int count, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        TEntry[] read = [.. entries.Where(entry => order.Compare(key(entry), after) > 0).Take(count)];
        Calls.Add((after, count, read.Length));
        return Task.FromResult<IReadOnlyList<TEntry>>(read);
    }
}
