namespace Epic.Testing;

/// <summary>
/// Locates source files without coupling structural checks to the process-test harness.
/// </summary>
internal static class RepositoryPaths
{
    /// <summary>
    /// Keeps paths valid when the runner uses an isolated artifacts directory.
    /// </summary>
    internal static string Root { get; } = FindRoot();

    private static string FindRoot()
    {
        var current = new DirectoryInfo(AppContext.BaseDirectory);
        while (current is not null && !File.Exists(Path.Combine(current.FullName, "Epic.slnx")))
        {
            current = current.Parent;
        }

        return current?.FullName ?? throw new InvalidOperationException("Repository not found.");
    }
}
