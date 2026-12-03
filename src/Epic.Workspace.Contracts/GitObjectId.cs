namespace Epic.Workspace.Contracts;

/// <summary>
/// Shares the full Git object ID syntax across the Workspace application and provider adapters.
/// </summary>
public static class GitObjectId
{
    /// <summary>
    /// Requires a complete object identity before selecting a commit by hash.
    /// </summary>
    public static bool IsFull(string? value) => value is { Length: 40 or 64 } && value.All(Uri.IsHexDigit);
}
