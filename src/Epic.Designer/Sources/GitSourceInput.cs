using Epic.Designer.Contracts;

namespace Epic.Designer;

/// <summary>
/// Validates source selections before the application sends them across the Git boundary.
/// </summary>
internal static class GitSourceInput
{
    /// <summary>
    /// Accepts a fully qualified branch and preserves its case.
    /// </summary>
    internal static string Ref(string value)
    {
        if (value is null || !value.StartsWith("refs/heads/", StringComparison.Ordinal) || value.Length > 1024
            || value.Contains("..", StringComparison.Ordinal) || value.Contains("@{", StringComparison.Ordinal)
            || value.EndsWith('.', StringComparison.Ordinal) || value.Any(character => char.IsWhiteSpace(character) || char.IsControl(character)
                || "~^:?*[\\".Contains(character, StringComparison.Ordinal))
            || value.Split('/').Any(part => part.Length == 0 || part.StartsWith('.', StringComparison.Ordinal) || part.EndsWith(".lock", StringComparison.Ordinal)))
        {
            throw new DesignerValidationException("Choose a fully qualified Git branch such as refs/heads/main.");
        }

        return value;
    }

    /// <summary>
    /// Requires an unabbreviated object identity.
    /// </summary>
    internal static string Commit(string value)
    {
        if (value is null || value.Length is not (40 or 64) || !value.All(Uri.IsHexDigit))
        {
            throw new DesignerValidationException("The source inspection needs a full Git commit ID.");
        }

        return value.ToLowerInvariant();
    }

    /// <summary>
    /// Bounds text reads and admits literal forward-slash Git paths.
    /// </summary>
    internal static CodeLocationInput Location(CodeLocationInput value, bool requireExplanation)
    {
        if (!IsRelativePath(value.RelativePath) || value.ArchiveEntryPath is { } entry && !IsRelativePath(entry) || value.StartLine < 1
            || value.EndLine < value.StartLine || value.EndLine - value.StartLine >= 1000
            || requireExplanation && string.IsNullOrWhiteSpace(value.Explanation))
        {
            throw new DesignerValidationException("The selection requires a relative file path, a valid range and an explanation when recording. Use a relative entry path for archive text.");
        }

        return value with { Explanation = value.Explanation?.Trim() ?? "" };
    }

    private static bool IsRelativePath(string path) => !string.IsNullOrWhiteSpace(path) && path.Length <= 4096
        && !path.Any(char.IsControl) && !path.Contains('\\', StringComparison.Ordinal)
        && !path.Split('/').Any(segment => segment is "" or "." or "..");
}
