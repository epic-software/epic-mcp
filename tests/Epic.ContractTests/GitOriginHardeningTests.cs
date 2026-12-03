using Epic.Infra.Git;

namespace Epic.ContractTests;

/// <summary>
/// Verifies that the origin query uses the same hardened Git start as checkout reads.
/// </summary>
[Property("Requirement", "git-origin-hardening")]
[NotInParallel]
public sealed class GitOriginHardeningTests
{
    private GitOriginQueryService Sut { get; } = new GitOriginQueryService();

    /// <summary>
    /// Git honors an inherited GIT_DIR over its working directory, so the query must remove it.
    /// </summary>
    [Test]
    public async Task Origin_IgnoresAGitDirectoryInheritedFromTheHostEnvironment(CancellationToken cancellationToken)
    {
        // Arrange
        using var registered = new TemporaryDirectory();
        using var other = new TemporaryDirectory();
        await GitOriginFixture.WriteAsync(registered.Path, "https://github.com/example/registered", cancellationToken);
        await GitOriginFixture.WriteAsync(other.Path, "https://github.com/example/other", cancellationToken);
        string? previous = Environment.GetEnvironmentVariable("GIT_DIR");
        Environment.SetEnvironmentVariable("GIT_DIR", Path.Combine(other.Path, ".git"));
        try
        {
            // Act
            string origin = await Sut.GetOriginAsync(registered.Path, cancellationToken);

            // Assert
            await Assert.That(origin).IsEqualTo("https://github.com/example/registered");
        }
        finally
        {
            Environment.SetEnvironmentVariable("GIT_DIR", previous);
        }
    }
}
