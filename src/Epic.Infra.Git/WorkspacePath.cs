namespace Epic.Infra.Git;

/// <summary>
/// Validates Epic-owned filesystem destinations with the host's path and link semantics.
/// </summary>
internal static class WorkspacePath
{
    /// <summary>
    /// Compares normalized paths using the host's case rule.
    /// </summary>
    internal static StringComparer Comparer => OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    /// <summary>
    /// Requires a strict descendant and excludes links on any existing path segment.
    /// </summary>
    internal static bool IsSafeDescendant(string parent, string path)
    {
        if (!Path.IsPathFullyQualified(path))
        {
            return false;
        }

        string relative = Path.GetRelativePath(parent, path);
        if (relative is "." or ".." || Path.IsPathRooted(relative)
            || relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal))
        {
            return false;
        }

        try
        {
            for (string? segment = path; segment is not null; segment = Path.GetDirectoryName(segment))
            {
                if (Attributes(segment) is { } attributes && (attributes & FileAttributes.ReparsePoint) != 0)
                {
                    return false;
                }
            }

            return true;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>
    /// Reads the entry itself, including links, and returns null for an absent entry.
    /// </summary>
    internal static FileAttributes? Attributes(string path)
    {
        try
        {
            return File.GetAttributes(path);
        }
        catch (Exception error) when (error is FileNotFoundException or DirectoryNotFoundException)
        {
            return null;
        }
    }
}
