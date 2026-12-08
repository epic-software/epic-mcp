namespace Epic.Primitives;

/// <summary>
/// Provides the case-folded key shared by workspace, catalog and model names.
/// </summary>
public static class ModelName
{
    /// <summary>
    /// Creates an invariant Unicode key for ordinal comparison without changing the displayed name.
    /// </summary>
    public static string Key(string value) => value.ToUpperInvariant();
}
