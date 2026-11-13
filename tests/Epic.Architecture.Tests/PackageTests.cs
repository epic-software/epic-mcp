using Xunit;

namespace Epic.Architecture.Tests;

[Trait("Boundary", "Process")]
[Collection(PublishedPackagesCollection.Name)]
public sealed class PackageTests
{
    /// <summary>
    /// Requires one complete release containing all built-in features and native SQLite assets.
    /// </summary>
    [Fact, Trait("Requirement", "single-release")]
    public void PublishedHost_ContainsAllModulesAndSqliteInOneDirectory()
    {
        string root = ServerProcess.PublishRoot;
        foreach (string name in new[] { "Workspace", "DomainDrivenDesign", "Index", "WorkspaceCatalog", "Reviews" })
        {
            Assert.True(File.Exists(Path.Combine(root, $"Epic.Modules.{name}.dll")));
        }
        Assert.True(File.Exists(Path.Combine(root, "Epic.Workspace.Contracts.dll")));
        Assert.True(File.Exists(Path.Combine(root, "Epic.Reviews.Contracts.dll")));
        Assert.True(File.Exists(Path.Combine(root, "Epic.Database.Migrations.dll")));
        Assert.NotEmpty(Directory.EnumerateFiles(root, "*e_sqlite3*", SearchOption.AllDirectories));
        Assert.False(Directory.Exists(Path.Combine(root, "modules")));
    }

    /// <summary>
    /// Makes stale plugin-directory configuration actionable before any protocol output.
    /// </summary>
    [Fact, Trait("Requirement", "selection")]
    public async Task Start_ExternalModuleRoot_RejectsUnsupportedConfiguration()
    {
        (int ExitCode, string Error, string Output) result = await ServerProcess.FailedStartAsync("", extra: new() { ["MCP_MODULE_ROOT"] = "old-modules" });
        Assert.Equal(1, result.ExitCode);
        Assert.StartsWith("MOD003:", result.Error, StringComparison.Ordinal);
        Assert.Contains("MCP_MODULE_ROOT", result.Error, StringComparison.Ordinal);
        Assert.Empty(result.Output);
    }

    /// <summary>
    /// Keeps the catalog dependency explicit rather than silently activating another feature.
    /// </summary>
    [Fact, Trait("Requirement", "selection")]
    public async Task Start_MissingRequiredFeature_FailsBeforeProtocolOutput()
    {
        (int ExitCode, string Error, string Output) result = await ServerProcess.FailedStartAsync("reviews");
        Assert.Equal(1, result.ExitCode);
        Assert.StartsWith("MOD012:", result.Error, StringComparison.Ordinal);
        Assert.Contains("workspace-catalog", result.Error, StringComparison.Ordinal);
        Assert.Empty(result.Output);
    }

    /// <summary>
    /// Exercises the real startup boundary with test-owned module factories.
    /// </summary>
    [Theory, Trait("Requirement", "startup-failures")]
    [InlineData("collision", "index,reviews,workspace-catalog", "MOD021")]
    [InlineData("id", "index", "MOD014")]
    [InlineData("initialize", "index", "MOD030")]
    [InlineData("registration", "index", "MOD020")]
    [InlineData("scope", "index", "MOD020")]
    public async Task Start_InjectedFailure_NeverStartsTransport(string mode, string selection, string code)
    {
        (int ExitCode, string Error, string Output) result = await ServerProcess.FailedStartAsync(selection, ServerProcess.FixtureRoot, new() { ["EPIC_FIXTURE"] = mode });
        Assert.Equal(1, result.ExitCode);
        Assert.Contains(result.Error.Split(Environment.NewLine), line => line.StartsWith(code + ":", StringComparison.Ordinal));
        Assert.Empty(result.Output);
    }
    [Theory, Trait("Requirement", "startup-failures")]
    [InlineData("registration-cancel")]
    [InlineData("mcp-cancel")]
    public async Task Registration_CancellationExitsWithoutWrappingItAsAModuleFailure(string mode)
    {
        (int ExitCode, string Error, string Output) result = await ServerProcess.FailedStartAsync("index", ServerProcess.FixtureRoot,
            new() { ["EPIC_FIXTURE"] = mode });

        Assert.Equal(130, result.ExitCode);
        Assert.DoesNotContain("MOD020", result.Error, StringComparison.Ordinal);
        Assert.Empty(result.Output);
    }

}
