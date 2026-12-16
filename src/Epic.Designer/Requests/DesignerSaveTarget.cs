namespace Epic.Designer.Requests;

/// <summary>
/// The target of a request that creates a thing in a place or edits a thing that exists: exactly one of the two.
/// </summary>
/// <typeparam name="TScope">What the address of the place that a new thing is created in is read into.</typeparam>
/// <typeparam name="TItem">What the address of the thing that is edited is read into.</typeparam>
public sealed record DesignerSaveTarget<TScope, TItem>
    where TScope : class
    where TItem : class
{
    /// <summary>
    /// Names the place of a new thing, or the thing that is edited.
    /// </summary>
    /// <param name="scope">The place that a new thing is created in, or <see langword="null"/> for an edit.</param>
    /// <param name="item">The thing that is edited, or <see langword="null"/> for a create.</param>
    /// <exception cref="ArgumentOutOfRangeException">Both or neither are given.</exception>
    public DesignerSaveTarget(TScope? scope, TItem? item)
    {
        if ((scope is null) == (item is null))
        {
            throw new ArgumentOutOfRangeException(nameof(item), "A target names either the place of a new thing or the thing that is edited.");
        }

        Scope = scope;
        Item = item;
    }

    /// <summary>
    /// Gets the place that a new thing is created in, or <see langword="null"/> for an edit.
    /// </summary>
    public TScope? Scope { get; }

    /// <summary>
    /// Gets the thing that is edited, or <see langword="null"/> for a create.
    /// </summary>
    public TItem? Item { get; }

    /// <summary>
    /// Gets whether the request edits a thing that exists.
    /// </summary>
    public bool Edits => Item is not null;

    /// <summary>
    /// Reads an address as the place of a new thing or as the thing that is edited.
    /// </summary>
    /// <param name="address">The address a caller gave.</param>
    /// <param name="readScope">Reads the address of a place.</param>
    /// <param name="readItem">Reads the address of a thing.</param>
    /// <returns>The target, or <see langword="null"/> when the address names neither.</returns>
    internal static DesignerSaveTarget<TScope, TItem>? Read(string address, Func<string, TScope?> readScope, Func<string, TItem?> readItem) =>
        readScope(address) is { } scope ? new(scope, null)
        : readItem(address) is { } item ? new(null, item)
        : null;
}
