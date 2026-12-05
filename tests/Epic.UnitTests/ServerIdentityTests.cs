using System.Reflection;
using System.Text.RegularExpressions;
using Epic.Mcp.Host;
using ModelContextProtocol.Protocol;

namespace Epic.UnitTests;

/// <summary>
/// Verifies the name and version the host reports to MCP clients.
/// </summary>
[Property("Boundary", "Unit")]
[Property("Requirement", "mcp-server-identity")]
public sealed class ServerIdentityTests
{
    /// <summary>
    /// The installed release wins over the stamped build version, and text that is not a version is never reported.
    /// </summary>
    /// <param name="installedRelease">Text of the installer's release file, or null when there is none.</param>
    /// <param name="stampedVersion">Informational version of the host assembly, or null when there is none.</param>
    /// <param name="expected">The version a client is told.</param>
    [Test]
    [Arguments("v1.4.0\r\n", "0.0.0-dev+8fa7ba4f2d98fb175f4c77cd4e61c311839efb56", "1.4.0")]
    [Arguments("v1.4.0-beta.3", "1.4.0-beta.1", "1.4.0-beta.3")]
    [Arguments("main-45-1", null, "main-45-1")]
    [Arguments(null, "0.0.0-dev+8fa7ba4f2d98fb175f4c77cd4e61c311839efb56", "0.0.0-dev+8fa7ba4f2d98")]
    [Arguments(null, "1.4.0+8fa7ba4", "1.4.0+8fa7ba4")]
    [Arguments(null, "1.4.0", "1.4.0")]
    [Arguments("", "1.4.0", "1.4.0")]
    [Arguments("<script>alert(1)</script>", "1.4.0", "1.4.0")]
    [Arguments("v1.4.0\nsecond line", "1.4.0-beta.1", "1.4.0-beta.1")]
    [Arguments(null, null, "0.0.0-dev")]
    [Arguments(null, "not a version", "0.0.0-dev")]
    public async Task ResolveVersion_ReleaseFileAndStampedVersion_ReportsTheInstalledReleaseFirst(string? installedRelease, string? stampedVersion, string expected)
    {
        // Arrange

        // Act
        string actual = ServerIdentity.ResolveVersion(installedRelease, stampedVersion);

        // Assert
        await Assert.That(actual).IsEqualTo(expected);
    }

    /// <summary>
    /// The build stamps the host assembly with the release it was given, or with the development version, and the
    /// host reports that instead of the SDK default of 1.0.0.
    /// </summary>
    /// <remarks>The test reads EPIC_VERSION as the build did, so it holds when both run in the same environment.</remarks>
    [Test]
    public async Task Create_RunningHostAssembly_ReportsEpicWithTheStampedVersion()
    {
        // Arrange
        string stamped = typeof(ServerIdentity).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()!.InformationalVersion;
        string built = Environment.GetEnvironmentVariable("EPIC_VERSION") is { Length: > 0 } release ? release.TrimStart('v') : "0.0.0-dev";

        // Act
        Implementation actual = ServerIdentity.Create();

        // Assert
        await Assert.That(stamped.Split('+')[0]).IsEqualTo(built);
        await Assert.That(actual.Name).IsEqualTo("epic");
        await Assert.That(actual.Title).IsEqualTo("Epic");
        await Assert.That(actual.Version).Matches(new Regex(@"^\d+\.\d+\.\d+"));
        await Assert.That(actual.Version.Split('+')[0]).IsEqualTo(built);
        await Assert.That(actual.WebsiteUrl).IsEqualTo("https://github.com/epic-software/epic-mcp");
    }
}
