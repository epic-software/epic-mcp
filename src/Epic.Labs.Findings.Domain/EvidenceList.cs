using System.Collections;

namespace Epic.Labs.Findings.Domain;

/// <summary>
/// Snapshots evidence with sequence equality, preserving the difference between empty and absent inventories.
/// </summary>
/// <typeparam name="T">An immutable evidence value or referenced immutable observation.</typeparam>
/// <remarks>Construction and equality take O(n) time. Construction enumerates once and copies values. Concurrent reads are safe when T is immutable.</remarks>
public sealed class EvidenceList<T> : IReadOnlyList<T>, IEquatable<EvidenceList<T>> where T : notnull
{
    private readonly T[] items;

    /// <summary>
    /// Detaches evidence from caller-owned collections without fabricating missing evidence.
    /// </summary>
    /// <param name="items">Non-null sequence; empty is allowed, null elements are rejected.</param>
    /// <exception cref="ArgumentException">The sequence or one of its elements is null.</exception>
    public EvidenceList(IEnumerable<T> items)
    {
        ArgumentNullException.ThrowIfNull(items);
        this.items = items.ToArray();
        if (this.items.Any(item => item is null)) throw new ArgumentException("Evidence cannot contain null elements.", nameof(items));
    }
    /// <inheritdoc/>
    public int Count => items.Length;
    /// <inheritdoc/>
    public T this[int index] => items[index];
    /// <inheritdoc/>
    public IEnumerator<T> GetEnumerator() => ((IEnumerable<T>)items).GetEnumerator();
    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    /// <inheritdoc/>
    public bool Equals(EvidenceList<T>? other) => ReferenceEquals(this, other) || other is not null && items.SequenceEqual(other.items);
    /// <inheritdoc/>
    public override bool Equals(object? obj) => obj is EvidenceList<T> other && Equals(other);
    /// <inheritdoc/>
    public override int GetHashCode()
    {
        var hash = new HashCode();
        foreach (var item in items) hash.Add(item);
        return hash.ToHashCode();
    }
}
