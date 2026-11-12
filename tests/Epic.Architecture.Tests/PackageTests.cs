using System.Text.Json;
using System.Xml.Linq;
using Xunit;

namespace Epic.Architecture.Tests;

[Trait("Boundary", "Process")]
[Collection(PublishedPackagesCollection.Name)]
public sealed class PackageTests
{
    [Theory, Trait("Requirement", "startup-failures")]
    [InlineData("contract", "MOD011")] [InlineData("requires", "MOD012")] [InlineData("cycle", "MOD013")]
    [InlineData("id", "MOD014")] [InlineData("path", "MOD020")] [InlineData("assembly", "MOD010")]
    public async Task Start_InvalidManifest_ExitsWithExpectedClassification(string defect, string code)
    {
        var root = ServerProcess.CopyModules();
        ApplyDefect(root, defect);

        var result = await ServerProcess.FailedStartAsync(defect == "cycle" ? "prompt-assistance,reviews" : "prompt-assistance", root);

        Assert.Equal(1, result.ExitCode);
        Assert.StartsWith(code + ":", result.Error, StringComparison.Ordinal);
        Assert.Empty(result.Output);
    }

    [Theory, Trait("Requirement", "workspace-catalog-contracts")]
    [InlineData("Epic.Providers.Contracts")]
    [InlineData("Epic.Labs.Workspace.Contracts")]
    [InlineData("Epic.Labs.Reviews.Contracts")]
    [InlineData("Epic.Labs.Index.Contracts")]
    public async Task CatalogContracts_RejectPrivateCopiesBeforeModuleLoading(string assembly)
    {
        var root = ServerProcess.CopyModules();
        File.Copy(Path.Combine(ServerProcess.PublishRoot, assembly + ".dll"), Path.Combine(root, "reviews", assembly + ".dll"));
        var result = await ServerProcess.FailedStartAsync("reviews", root);
        Assert.Equal(1, result.ExitCode);
        Assert.Contains("Private contract copy", result.Error, StringComparison.Ordinal);
        Assert.Empty(result.Output);
    }

    [Theory, Trait("Requirement", "composition-isolation")]
    [InlineData(false)] [InlineData(true)]
    public async Task Probe_UnselectedBrokenDependency_DoesNotLoadPromptAssistance(bool corrupt)
    {
        var root = BrokenPrompt(corrupt);
        await using var server = await ServerProcess.StartAsync("reviews", root);

        var result = await server.ProbeAsync();

        var names = result.GetProperty("contexts").EnumerateArray().SelectMany(context => context.GetProperty("assemblies").EnumerateArray()).Select(assembly => assembly.GetProperty("name").GetString()).ToArray();
        Assert.DoesNotContain("Epic.PromptAssistance", names);
        Assert.True(result.GetProperty("ready").GetBoolean());
    }

    [Theory, Trait("Requirement", "startup-failures")]
    [InlineData(false)] [InlineData(true)]
    public async Task Start_SelectedBrokenDependency_FailsIntegrityBeforeTransport(bool corrupt)
    {
        var root = BrokenPrompt(corrupt);

        var result = await ServerProcess.FailedStartAsync("prompt-assistance", root);

        Assert.Equal(1, result.ExitCode);
        Assert.StartsWith("MOD020:", result.Error, StringComparison.Ordinal);
        Assert.Empty(result.Output);
    }

    [Theory, Trait("Requirement", "startup-failures")]
    [InlineData("collision", "prompt-assistance,reviews", "MOD021")]
    [InlineData("id", "prompt-assistance", "MOD014")]
    [InlineData("initialize", "prompt-assistance", "MOD030")]
    [InlineData("registration", "prompt-assistance", "MOD020")]
    [InlineData("scope", "prompt-assistance", "MOD020")]
    public async Task Start_InjectedFailure_NeverStartsTransport(string mode, string selection, string code)
    {
        var root = Path.Combine(ServerProcess.FixtureRoot, "modules");

        var result = await ServerProcess.FailedStartAsync(selection, root, new() { ["EPIC_FIXTURE"] = mode });

        Assert.Equal(1, result.ExitCode);
        Assert.StartsWith(code + ":", result.Error, StringComparison.Ordinal);
        Assert.Empty(result.Output);
    }

    [Fact, Trait("Requirement", "composition-isolation")]
    public async Task Probe_ConflictingPrivateVersions_BindsEachVersionInItsOwnContext()
    {
        await using var server = await ServerProcess.StartAsync("prompt-assistance,reviews", Path.Combine(ServerProcess.FixtureRoot, "modules"));

        var result = await server.ProbeAsync();

        var versions = result.GetProperty("contexts").EnumerateArray().Where(context => context.GetProperty("name").GetString()!.StartsWith("module:", StringComparison.Ordinal))
            .Select(context => new KeyValuePair<string, string?>(context.GetProperty("name").GetString()!,
                context.GetProperty("assemblies").EnumerateArray().Single(assembly => assembly.GetProperty("name").GetString() == "PrivateLib").GetProperty("version").GetString()))
            .OrderBy(item => item.Key, StringComparer.Ordinal).ToArray();
        Assert.Equal(new[] { new KeyValuePair<string, string?>("module:prompt-assistance", "1.0.0.0"), new("module:reviews", "2.0.0.0") }, versions);
    }

    [Theory, Trait("Requirement", "project-boundaries")]
    [InlineData("Epic.Ado.Connector", "../Epic.Providers.Contracts/Epic.Providers.Contracts.csproj")]
    [InlineData("Epic.Providers.Contracts")]
    [InlineData("Epic.Infra.Sql", "../Epic.Configuration/Epic.Configuration.csproj", "../Epic.Labs.Reviews.Domain/Epic.Labs.Reviews.Domain.csproj", "../Epic.Labs.Workspace.Contracts/Epic.Labs.Workspace.Contracts.csproj", "../Epic.Labs.Workspace.Domain/Epic.Labs.Workspace.Domain.csproj", "../Epic.Providers.Contracts/Epic.Providers.Contracts.csproj")]
    [InlineData("Epic.Labs.Reviews", "../Epic.Configuration/Epic.Configuration.csproj", "../Epic.Infra.Sql/Epic.Infra.Sql.csproj", "../Epic.Labs.Reviews.Contracts/Epic.Labs.Reviews.Contracts.csproj", "../Epic.Labs.Reviews.Domain/Epic.Labs.Reviews.Domain.csproj", "../Epic.Labs.Workspace.Contracts/Epic.Labs.Workspace.Contracts.csproj", "../Epic.Mcp/Epic.Mcp.csproj", "../Epic.Providers.Contracts/Epic.Providers.Contracts.csproj")]
    [InlineData("Epic.Infra.Git", "../Epic.Providers.Contracts/Epic.Providers.Contracts.csproj")]
    [InlineData("Epic.Reviews.Package", "../Epic.Ado.Connector/Epic.Ado.Connector.csproj", "../Epic.Configuration/Epic.Configuration.csproj", "../Epic.Infra.Git/Epic.Infra.Git.csproj", "../Epic.Infra.Sql/Epic.Infra.Sql.csproj", "../Epic.Labs.Reviews/Epic.Labs.Reviews.csproj", "../Epic.Mcp/Epic.Mcp.csproj", "../Epic.Providers.Contracts/Epic.Providers.Contracts.csproj")]
    [InlineData("Epic.Labs.Reviews.Domain")]
    [InlineData("Epic.Labs.Reviews.Contracts", "../Epic.Providers.Contracts/Epic.Providers.Contracts.csproj")]
    [InlineData("Epic.Labs.Index", "../Epic.Infra.Sql/Epic.Infra.Sql.csproj", "../Epic.Labs.Index.Contracts/Epic.Labs.Index.Contracts.csproj", "../Epic.Labs.Index.Domain/Epic.Labs.Index.Domain.csproj", "../Epic.Labs.Workspace.Contracts/Epic.Labs.Workspace.Contracts.csproj", "../Epic.Mcp/Epic.Mcp.csproj")]
    [InlineData("Epic.Labs.Index.Domain")]
    [InlineData("Epic.Labs.Index.Contracts")]
    [InlineData("Epic.Labs.Workspace", "../Epic.Configuration/Epic.Configuration.csproj", "../Epic.Infra.Sql/Epic.Infra.Sql.csproj", "../Epic.Labs.Index.Contracts/Epic.Labs.Index.Contracts.csproj", "../Epic.Labs.Reviews.Contracts/Epic.Labs.Reviews.Contracts.csproj", "../Epic.Labs.Workspace.Contracts/Epic.Labs.Workspace.Contracts.csproj", "../Epic.Labs.Workspace.Domain/Epic.Labs.Workspace.Domain.csproj", "../Epic.Mcp/Epic.Mcp.csproj", "../Epic.Providers.Contracts/Epic.Providers.Contracts.csproj")]
    [InlineData("Epic.Workspace.Package", "../Epic.Ado.Connector/Epic.Ado.Connector.csproj", "../Epic.Configuration/Epic.Configuration.csproj", "../Epic.Infra.Sql/Epic.Infra.Sql.csproj", "../Epic.Labs.Workspace/Epic.Labs.Workspace.csproj", "../Epic.Mcp/Epic.Mcp.csproj", "../Epic.Providers.Contracts/Epic.Providers.Contracts.csproj")]
    [InlineData("Epic.PromptAssistance", "../Epic.Mcp/Epic.Mcp.csproj")]
    [InlineData("Epic.Mcp.Host", "../Epic.Labs.Index.Contracts/Epic.Labs.Index.Contracts.csproj", "../Epic.Labs.Reviews.Contracts/Epic.Labs.Reviews.Contracts.csproj", "../Epic.Labs.Workspace.Contracts/Epic.Labs.Workspace.Contracts.csproj", "../Epic.Mcp/Epic.Mcp.csproj", "../Epic.Providers.Contracts/Epic.Providers.Contracts.csproj")]
    [InlineData("Epic.Mcp")]
    [InlineData("Epic.Labs.Workspace.Domain")]
    [InlineData("Epic.Labs.Workspace.Contracts", "../Epic.Providers.Contracts/Epic.Providers.Contracts.csproj")]
    [InlineData("Epic.Configuration")]
    public void ReadProject_ProductionProject_HasOnlyExpectedProjectDependencies(string project, params string[] expected)
    {
        var path = Path.Combine(ServerProcess.Repository, "src", project, project + ".csproj");

        var document = XDocument.Load(path);
        var result = document.Descendants("ProjectReference").Select(element => (string)element.Attribute("Include")!);

        Assert.Equal(expected, result.Order(StringComparer.Ordinal));
        if (project is "Epic.Providers.Contracts" or "Epic.Labs.Workspace.Domain" or "Epic.Labs.Workspace.Contracts" or "Epic.Configuration" or "Epic.Labs.Reviews.Domain" or "Epic.Labs.Reviews.Contracts" or "Epic.Labs.Index.Domain" or "Epic.Labs.Index.Contracts")
            Assert.Empty(document.Descendants("PackageReference"));
    }

    private static string BrokenPrompt(bool corrupt)
    {
        var root = ServerProcess.CopyModules(Path.Combine(ServerProcess.FixtureRoot, "modules"));
        var path = Path.Combine(root, "prompt-assistance", "PrivateLib.dll");
        if (corrupt) File.WriteAllBytes(path, [1, 2, 3]); else File.Delete(path);
        return root;
    }

    private static void ApplyDefect(string root, string defect)
    {
        ServerProcess.ChangeManifest(root, "prompt-assistance", manifest =>
        {
            switch (defect)
            {
                case "contract": manifest["contractApi"] = 2; break;
                case "requires":
                case "cycle": manifest["requires"] = new System.Text.Json.Nodes.JsonArray("reviews"); break;
                case "id": manifest["id"] = "wrong"; break;
                case "path": manifest["entryAssembly"] = "../Epic.PromptAssistance.dll"; break;
                case "assembly": File.Delete(Path.Combine(root, "prompt-assistance", "Epic.PromptAssistance.dll")); break;
                default: throw new ArgumentOutOfRangeException(nameof(defect));
            }
        });
        if (defect == "cycle") ServerProcess.ChangeManifest(root, "reviews", manifest => manifest["requires"] = new System.Text.Json.Nodes.JsonArray("prompt-assistance"));
    }
}
