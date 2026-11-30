namespace Epic.ContractTests;

/// <summary>
/// Gives contract tests a checkout whose origin can be read by real Git.
/// </summary>
internal static class GitOriginFixture
{
    /// <summary>
    /// Sets up the temporary checkout or replaces its origin before the next read.
    /// </summary>
    internal static async Task WriteAsync(string checkout, string origin, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        string git = Path.Combine(checkout, ".git");
        Directory.CreateDirectory(Path.Combine(git, "objects"));
        Directory.CreateDirectory(Path.Combine(git, "refs"));
        await File.WriteAllTextAsync(Path.Combine(git, "HEAD"), "ref: refs/heads/main\r\n", cancellationToken);
        await File.WriteAllTextAsync(Path.Combine(git, "config"),
            "[core]\r\nrepositoryformatversion = 0\r\nbare = false\r\n[remote \"origin\"]\r\nurl = " + origin + "\r\n", cancellationToken);
    }
}
