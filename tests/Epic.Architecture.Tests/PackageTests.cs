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

        var result = await ServerProcess.FailedStartAsync(defect == "cycle" ? "analysis,findings" : "analysis", root);

        Assert.Equal(1, result.ExitCode);
        Assert.StartsWith(code + ":", result.Error, StringComparison.Ordinal);
        Assert.Empty(result.Output);
    }

    [Theory, Trait("Requirement", "composition-isolation")]
    [InlineData(false)] [InlineData(true)]
    public async Task Probe_UnselectedBrokenDependency_DoesNotLoadAnalysis(bool corrupt)
    {
        var root = BrokenAnalysis(corrupt);
        await using var server = await ServerProcess.StartAsync("findings", root);

        var result = await server.ProbeAsync();

        var names = result.GetProperty("contexts").EnumerateArray().SelectMany(context => context.GetProperty("assemblies").EnumerateArray()).Select(assembly => assembly.GetProperty("name").GetString()).ToArray();
        Assert.DoesNotContain("Epic.Analysis", names);
        Assert.DoesNotContain(names, name => name!.StartsWith("Microsoft.CodeAnalysis", StringComparison.Ordinal));
        Assert.True(result.GetProperty("ready").GetBoolean());
    }

    [Theory, Trait("Requirement", "startup-failures")]
    [InlineData(false)] [InlineData(true)]
    public async Task Start_SelectedBrokenDependency_FailsIntegrityBeforeTransport(bool corrupt)
    {
        var root = BrokenAnalysis(corrupt);

        var result = await ServerProcess.FailedStartAsync("analysis", root);

        Assert.Equal(1, result.ExitCode);
        Assert.StartsWith("MOD020:", result.Error, StringComparison.Ordinal);
        Assert.Empty(result.Output);
    }

    [Theory, Trait("Requirement", "startup-failures")]
    [InlineData("collision", "analysis,findings", "MOD021")]
    [InlineData("id", "analysis", "MOD014")]
    [InlineData("initialize", "analysis", "MOD030")]
    [InlineData("registration", "analysis", "MOD020")]
    [InlineData("scope", "analysis", "MOD020")]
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
        await using var server = await ServerProcess.StartAsync("analysis,findings", Path.Combine(ServerProcess.FixtureRoot, "modules"));

        var result = await server.ProbeAsync();

        var versions = result.GetProperty("contexts").EnumerateArray().Where(context => context.GetProperty("name").GetString()!.StartsWith("module:", StringComparison.Ordinal))
            .Select(context => new KeyValuePair<string, string?>(context.GetProperty("name").GetString()!,
                context.GetProperty("assemblies").EnumerateArray().Single(assembly => assembly.GetProperty("name").GetString() == "PrivateLib").GetProperty("version").GetString()))
            .OrderBy(item => item.Key, StringComparer.Ordinal).ToArray();
        Assert.Equal(new[] { new KeyValuePair<string, string?>("module:analysis", "1.0.0.0"), new("module:findings", "2.0.0.0") }, versions);
    }

    [Theory, Trait("Requirement", "project-boundaries")]
    [InlineData("Epic.Analysis", "../Epic.Mcp/Epic.Mcp.csproj")]
    [InlineData("Epic.Ado.Connector", "../Epic.Contracts/Epic.Contracts.csproj", "../Epic.Ports/Epic.Ports.csproj")]
    [InlineData("Epic.Contracts")]
    [InlineData("Epic.Ports", "../Epic.Contracts/Epic.Contracts.csproj", "../Epic.Domain/Epic.Domain.csproj")]
    [InlineData("Epic.Infra.Sql", "../Epic.Domain/Epic.Domain.csproj")]
    [InlineData("Epic.Labs.Findings", "../Epic.Infra.Sql/Epic.Infra.Sql.csproj", "../Epic.Mcp/Epic.Mcp.csproj")]
    [InlineData("Epic.Labs.Index", "../Epic.Contracts/Epic.Contracts.csproj", "../Epic.Infra.Sql/Epic.Infra.Sql.csproj",
        "../Epic.Labs.Index.Domain/Epic.Labs.Index.Domain.csproj", "../Epic.Mcp/Epic.Mcp.csproj")]
    [InlineData("Epic.Labs.Index.Domain")]
    [InlineData("Epic.Labs.Workspace", "../Epic.Contracts/Epic.Contracts.csproj",
        "../Epic.Infra.Sql/Epic.Infra.Sql.csproj", "../Epic.Mcp/Epic.Mcp.csproj", "../Epic.Ports/Epic.Ports.csproj")]
    [InlineData("Epic.Workspace.Package", "../Epic.Ado.Connector/Epic.Ado.Connector.csproj", "../Epic.Infra.Sql/Epic.Infra.Sql.csproj",
        "../Epic.Labs.Workspace/Epic.Labs.Workspace.csproj", "../Epic.Mcp/Epic.Mcp.csproj", "../Epic.Ports/Epic.Ports.csproj")]
    [InlineData("Epic.Findings.Db", "../Epic.Infra.Sql/Epic.Infra.Sql.csproj")]
    [InlineData("Epic.PromptAssistance", "../Epic.Mcp/Epic.Mcp.csproj")]
    [InlineData("Epic.Mcp.Host", "../Epic.Mcp/Epic.Mcp.csproj")]
    [InlineData("Epic.Mcp")]
    [InlineData("Epic.Domain")]
    public void ReadProject_ProductionProject_HasOnlyExpectedProjectDependencies(string project, params string[] expected)
    {
        var path = Path.Combine(ServerProcess.Repository, "src", project, project + ".csproj");

        var document = XDocument.Load(path);
        var result = document.Descendants("ProjectReference").Select(element => (string)element.Attribute("Include")!);

        Assert.Equal(expected, result.Order(StringComparer.Ordinal));
        if (project is "Epic.Contracts" or "Epic.Domain" or "Epic.Labs.Index.Domain" or "Epic.Ports")
            Assert.Empty(document.Descendants("PackageReference"));
    }

    private static string BrokenAnalysis(bool corrupt)
    {
        var root = ServerProcess.CopyModules();
        var path = Path.Combine(root, "analysis", "Microsoft.CodeAnalysis.CSharp.dll");
        if (corrupt) File.WriteAllBytes(path, [1, 2, 3]); else File.Delete(path);
        return root;
    }

    private static void ApplyDefect(string root, string defect)
    {
        ServerProcess.ChangeManifest(root, "analysis", manifest =>
        {
            switch (defect)
            {
                case "contract": manifest["contractApi"] = 2; break;
                case "requires":
                case "cycle": manifest["requires"] = new System.Text.Json.Nodes.JsonArray("findings"); break;
                case "id": manifest["id"] = "wrong"; break;
                case "path": manifest["entryAssembly"] = "../Epic.Analysis.dll"; break;
                case "assembly": File.Delete(Path.Combine(root, "analysis", "Epic.Analysis.dll")); break;
                default: throw new ArgumentOutOfRangeException(nameof(defect));
            }
        });
        if (defect == "cycle") ServerProcess.ChangeManifest(root, "findings", manifest => manifest["requires"] = new System.Text.Json.Nodes.JsonArray("analysis"));
    }
}
