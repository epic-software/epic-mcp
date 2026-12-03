
namespace Epic.Process.Tests;

[Property("Boundary", "Process")]
[ParallelGroup("Published hosts")]
public sealed class PackageTests
{
    private static string Sut => ServerProcess.PublishRoot;

    /// <summary>
    /// Requires one complete release containing all built-in features and native SQLite assets.
    /// </summary>
    [Test, Property("Requirement", "single-release")]
    public async Task PublishedHost_ContainsAllModulesAndSqliteInOneDirectory()
    {
        // Arrange

        // Act
        string root = Sut;

        // Assert
        foreach (string name in new[] { "Workspace", "Index", "WorkspaceCatalog", "Reviews" })
        {
            await Assert.That(File.Exists(Path.Combine(root, $"Epic.Modules.{name}.dll"))).IsTrue();
        }
        await Assert.That(File.Exists(Path.Combine(root, "Epic.Workspace.Contracts.dll"))).IsTrue();
        await Assert.That(File.Exists(Path.Combine(root, "Epic.Reviews.Contracts.dll"))).IsTrue();
        await Assert.That(File.Exists(Path.Combine(root, "Epic.Database.Migrations.dll"))).IsTrue();
        await Assert.That(Directory.EnumerateFiles(root, "*e_sqlite3*", SearchOption.AllDirectories)).IsNotEmpty();
        await Assert.That(Directory.Exists(Path.Combine(root, "modules"))).IsFalse();
    }

    /// <summary>
    /// Makes stale plugin-directory configuration actionable before any protocol output.
    /// </summary>
    [Test, Property("Requirement", "selection")]
    public async Task Start_ExternalModuleRoot_RejectsUnsupportedConfiguration()
    {
        // Arrange

        // Act
        (int ExitCode, string Error, string Output) result = await ServerProcess.FailedStartAsync("", extra: new() { ["MCP_MODULE_ROOT"] = "old-modules" });

        // Assert
        await Assert.That(result.ExitCode).IsEqualTo(1);
        await Assert.That(result.Error).StartsWith("MOD003:", StringComparison.Ordinal);
        await Assert.That(result.Error).Contains("MCP_MODULE_ROOT", StringComparison.Ordinal);
        await Assert.That(result.Output).IsEmpty();
    }

    /// <summary>
    /// Keeps the catalog dependency explicit rather than silently activating another feature.
    /// </summary>
    [Test, Property("Requirement", "selection")]
    public async Task Start_MissingRequiredFeature_FailsBeforeProtocolOutput()
    {
        // Arrange

        // Act
        (int ExitCode, string Error, string Output) result = await ServerProcess.FailedStartAsync("reviews");

        // Assert
        await Assert.That(result.ExitCode).IsEqualTo(1);
        await Assert.That(result.Error).StartsWith("MOD012:", StringComparison.Ordinal);
        await Assert.That(result.Error).Contains("workspace-catalog", StringComparison.Ordinal);
        await Assert.That(result.Output).IsEmpty();
    }

    /// <summary>
    /// Exercises the real startup boundary with test-owned module factories.
    /// </summary>
    [Test, Property("Requirement", "startup-failures")]
    [Arguments("collision", "index,reviews,workspace-catalog", "MOD021")]
    [Arguments("id", "index", "MOD014")]
    [Arguments("initialize", "index", "MOD030")]
    [Arguments("registration", "index", "MOD020")]
    [Arguments("scope", "index", "MOD020")]
    public async Task Start_InjectedFailure_NeverStartsTransport(string mode, string selection, string code)
    {
        // Arrange

        // Act
        (int ExitCode, string Error, string Output) result = await ServerProcess.FailedStartAsync(selection, ServerProcess.FixtureRoot, new() { ["EPIC_FIXTURE"] = mode });

        // Assert
        await Assert.That(result.ExitCode).IsEqualTo(1);
        await Assert.That(result.Error.Split(Environment.NewLine)).Contains(line => line.StartsWith(code + ":", StringComparison.Ordinal));
        await Assert.That(result.Output).IsEmpty();
    }
    [Test, Property("Requirement", "startup-failures")]
    [Arguments("registration-cancel")]
    [Arguments("mcp-cancel")]
    public async Task Registration_CancellationExitsWithoutWrappingItAsAModuleFailure(string mode)
    {
        // Arrange

        // Act
        (int ExitCode, string Error, string Output) result = await ServerProcess.FailedStartAsync("index", ServerProcess.FixtureRoot,
            new() { ["EPIC_FIXTURE"] = mode });

        // Assert
        await Assert.That(result.ExitCode).IsEqualTo(130);
        await Assert.That(result.Error).DoesNotContain("MOD020", StringComparison.Ordinal);
        await Assert.That(result.Output).IsEmpty();
    }

}
