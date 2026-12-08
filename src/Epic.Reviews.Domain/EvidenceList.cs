using System.Collections;

namespace Epic.Reviews.Domain;

/// <summary>
/// Snapshots evidence with sequence equality, preserving the difference between empty and absent inventories.
/// </summary>
/// <typeparam name="T">An immutable evidence value or referenced immutable observation.</typeparam>
/// <remarks>Construction and equality take O(n) time. Construction enumerates once and copies values. Concurrent reads are safe when T is immutable.</remarks>
public sealed class EvidenceList<T> : IReadOnlyList<T>, IEquatable<EvidenceList<T>> where T : notnull
{
    private readonly T[] _items;

    /// <summary>
    /// Detaches evidence from caller-owned collections without fabricating missing evidence.
    /// </summary>
    /// <param name="items">Non-null sequence; empty is allowed, null elements are rejected.</param>
    /// <exception cref="ArgumentNullException">The sequence is null.</exception>
    /// <exception cref="ReviewRuleException">An element is null.</exception>
    public EvidenceList(IEnumerable<T> items)
    {
        ArgumentNullException.ThrowIfNull(items);
        _items = items.ToArray();
        if (_items.Any(item => item is null))
        {
            throw new ReviewRuleException("Evidence cannot contain null elements.", nameof(items));
        }
    }
    /// <inheritdoc/>
    public int Count => _items.Length;
    /// <inheritdoc/>
    public T this[int index] => _items[index];
    /// <inheritdoc/>
    public IEnumerator<T> GetEnumerator() => ((IEnumerable<T>)_items).GetEnumerator();
    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    /// <inheritdoc/>
    public bool Equals(EvidenceList<T>? other) => ReferenceEquals(this, other) || other is not null && _items.SequenceEqual(other._items);
    /// <inheritdoc/>
    public override bool Equals(object? obj) => obj is EvidenceList<T> other && Equals(other);
    /// <inheritdoc/>
    public override int GetHashCode()
    {
        var hash = new HashCode();
        foreach (T item in _items)
        {
            hash.Add(item);
        }

        return hash.ToHashCode();
    }
}
