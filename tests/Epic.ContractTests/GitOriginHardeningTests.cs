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
        CancellationToken cancellation = TestContext.Current.CancellationToken;
        await GitOriginFixture.WriteAsync(registered.Path, "https://github.com/example/registered", cancellation);
        await GitOriginFixture.WriteAsync(other.Path, "https://github.com/example/other", cancellation);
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
}
