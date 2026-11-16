using Epic.Infra.Git;
using Xunit;

namespace Epic.ContractTests;

/// <summary>
/// Keeps tests that change the process environment from running beside other collections.
/// </summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class ProcessEnvironmentCollection
{
    /// <summary>
    /// Names the collection for tests that set process environment variables.
    /// </summary>
    public const string Name = "Process environment";
}

/// <summary>
/// Verifies that the origin query uses the same hardened Git start as checkout reads.
/// </summary>
[Trait("Requirement", "git-origin-hardening")]
[Collection(ProcessEnvironmentCollection.Name)]
public sealed class GitOriginHardeningTests
{
    /// <summary>
    /// Git honors an inherited GIT_DIR over its working directory, so the query must remove it.
    /// </summary>
    [Fact]
    public async Task Origin_IgnoresAGitDirectoryInheritedFromTheHostEnvironment()
    {
        using var registered = new TemporaryDirectory();
        using var other = new TemporaryDirectory();
        await CreateRepositoryAsync(registered.Path, "https://github.com/example/registered");
        await CreateRepositoryAsync(other.Path, "https://github.com/example/other");
        string? previous = Environment.GetEnvironmentVariable("GIT_DIR");
        Environment.SetEnvironmentVariable("GIT_DIR", Path.Combine(other.Path, ".git"));
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));

            string origin = await new GitOriginQueryService().GetOriginAsync(registered.Path, timeout.Token);

            Assert.Equal("https://github.com/example/registered", origin);
        }
        finally
        {
            Environment.SetEnvironmentVariable("GIT_DIR", previous);
        }
    }

    private static async Task CreateRepositoryAsync(string root, string origin)
    {
        string git = Path.Combine(root, ".git");
        Directory.CreateDirectory(Path.Combine(git, "objects"));
        Directory.CreateDirectory(Path.Combine(git, "refs"));
        await File.WriteAllTextAsync(Path.Combine(git, "HEAD"), "ref: refs/heads/main\r\n");
        await File.WriteAllTextAsync(Path.Combine(git, "config"),
            "[core]\r\nrepositoryformatversion = 0\r\nbare = false\r\n[remote \"origin\"]\r\nurl = " + origin + "\r\n");
    }
}
