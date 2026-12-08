namespace Epic.Designer.Domain;

/// <summary>
/// Supplies the invariant uppercase key used for ordinal name equality within the owning scope.
/// </summary>
/// <remarks>
/// The key is the name in invariant upper case. The aggregate compares keys and the unique indexes store
/// them as text, so every writer must use this one form.
/// </remarks>
public static class DesignerNameKey
{
    /// <summary>
    /// Writes the key of a name.
    /// </summary>
    /// <param name="name">The concept or field name as it was admitted.</param>
    /// <returns>The ordinal key the aggregate and storage share.</returns>
    public static string Write(string name) => name.ToUpperInvariant();
}
