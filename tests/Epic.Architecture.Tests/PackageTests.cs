using System.Text.Json;
using Xunit;

namespace Epic.Architecture.Tests;

[Trait("Boundary", "Process")]
[Collection(PublishedPackagesCollection.Name)]
public sealed class PackageTests
{
    [Fact, Trait("Requirement", "module-removal")]
    public void PublishedModules_ContainOnlySupportedPackages()
    {
        var modules = Directory.EnumerateDirectories(Path.Combine(ServerProcess.PublishRoot, "modules"))
            .Select(Path.GetFileName).Order(StringComparer.Ordinal);
        Assert.Equal(new[] { "domain-driven-design", "index", "reviews", "workspace", "workspace-catalog" }, modules);
    }

    [Theory, Trait("Requirement", "selection")]
    [InlineData("")] [InlineData("reviews,workspace-catalog")] [InlineData("index")]
    public async Task Start_MissingWorkspaceModule_RejectsEveryCompositionBeforeTransport(string selection)
    {
        var root = ServerProcess.CopyModules();
        File.Delete(Path.Combine(root, "workspace", "Epic.Modules.Workspace.dll"));

        var result = await ServerProcess.FailedStartAsync(selection, root);

        Assert.Equal(1, result.ExitCode);
        Assert.StartsWith("MOD010:", result.Error, StringComparison.Ordinal);
        Assert.Contains("workspace", result.Error, StringComparison.Ordinal);
        Assert.Empty(result.Output);
    }

    [Theory, Trait("Requirement", "selection")]
    [InlineData("reviews,workspace-catalog")] [InlineData("index")]
    public void PublishedManifest_OptionalFeature_RequiresItsSharedOwners(string module)
    {
        using var manifest = JsonDocument.Parse(File.ReadAllText(Path.Combine(ServerProcess.PublishRoot, "modules", module.Split(',')[0], "module.json")));

        Assert.Equal(module == "reviews,workspace-catalog" ? new[] { "workspace", "workspace-catalog" } : new[] { "workspace" }, manifest.RootElement.GetProperty("requires").EnumerateArray().Select(item => item.GetString()));
    }

    [Theory, Trait("Requirement", "startup-failures")]
    [InlineData("contract", "MOD011")] [InlineData("requires", "MOD012")] [InlineData("cycle", "MOD013")]
    [InlineData("id", "MOD014")] [InlineData("path", "MOD020")] [InlineData("assembly", "MOD010")]
    public async Task Start_InvalidManifest_ExitsWithExpectedClassification(string defect, string code)
    {
        var root = ServerProcess.CopyModules();
        ApplyDefect(root, defect);

        var result = await ServerProcess.FailedStartAsync(defect == "cycle" ? "index,reviews,workspace-catalog" : "index", root);

        Assert.Equal(1, result.ExitCode);
        Assert.Contains(code + ":", result.Error, StringComparison.Ordinal);
        Assert.Empty(result.Output);
    }

    [Theory, Trait("Requirement", "workspace-catalog-contracts")]
    [InlineData("Epic.Reviews.Contracts")]
    [InlineData("Epic.Configuration")]
    [InlineData("Epic.Workspace.Contracts")]
    public async Task CatalogContracts_RejectPrivateCopiesBeforeModuleLoading(string assembly)
    {
        var root = ServerProcess.CopyModules();
        File.Copy(Path.Combine(ServerProcess.PublishRoot, assembly + ".dll"), Path.Combine(root, "reviews", assembly + ".dll"));
        var result = await ServerProcess.FailedStartAsync("reviews,workspace-catalog", root);
        Assert.Equal(1, result.ExitCode);
        Assert.Contains("Private contract copy", result.Error, StringComparison.Ordinal);
        Assert.Empty(result.Output);
    }

    [Theory, Trait("Requirement", "composition-isolation")]
    [InlineData(false)] [InlineData(true)]
    public async Task Probe_UnselectedBrokenDependency_DoesNotLoadIndex(bool corrupt)
    {
        var root = BrokenIndex(corrupt);
        await using var server = await ServerProcess.StartAsync("reviews,workspace-catalog", root);

        var result = await server.ProbeAsync();

        var names = result.GetProperty("contexts").EnumerateArray().SelectMany(context => context.GetProperty("assemblies").EnumerateArray()).Select(assembly => assembly.GetProperty("name").GetString()).ToArray();
        Assert.DoesNotContain("Epic.Modules.Index", names);
        Assert.True(result.GetProperty("ready").GetBoolean());
    }

    [Theory, Trait("Requirement", "startup-failures")]
    [InlineData(false)] [InlineData(true)]
    public async Task Start_SelectedBrokenDependency_FailsIntegrityBeforeTransport(bool corrupt)
    {
        var root = BrokenIndex(corrupt);

        var result = await ServerProcess.FailedStartAsync("index", root);

        Assert.Equal(1, result.ExitCode);
        Assert.StartsWith("MOD020:", result.Error, StringComparison.Ordinal);
        Assert.Empty(result.Output);
    }

    [Theory, Trait("Requirement", "startup-failures")]
    [InlineData("collision", "index,reviews,workspace-catalog", "MOD021")]
    [InlineData("id", "index", "MOD014")]
    [InlineData("initialize", "index", "MOD030")]
    [InlineData("registration", "index", "MOD020")]
    [InlineData("scope", "index", "MOD020")]
    public async Task Start_InjectedFailure_NeverStartsTransport(string mode, string selection, string code)
    {
        var root = Path.Combine(ServerProcess.FixtureRoot, "modules");

        var result = await ServerProcess.FailedStartAsync(selection, root, new() { ["EPIC_FIXTURE"] = mode });

        Assert.Equal(1, result.ExitCode);
        Assert.Contains(result.Error.Split(Environment.NewLine), line => line.StartsWith(code + ":", StringComparison.Ordinal));
        Assert.Empty(result.Output);
    }

    [Fact, Trait("Requirement", "composition-isolation")]
    public async Task Probe_ConflictingPrivateVersions_BindsEachVersionInItsOwnContext()
    {
        await using var server = await ServerProcess.StartAsync("index,reviews,workspace-catalog", Path.Combine(ServerProcess.FixtureRoot, "modules"));

        var result = await server.ProbeAsync();

        var versions = result.GetProperty("contexts").EnumerateArray().Where(context => context.GetProperty("name").GetString() is "module:index" or "module:reviews")
            .Select(context => new KeyValuePair<string, string?>(context.GetProperty("name").GetString()!,
                context.GetProperty("assemblies").EnumerateArray().Single(assembly => assembly.GetProperty("name").GetString() == "PrivateLib").GetProperty("version").GetString()))
            .OrderBy(item => item.Key, StringComparer.Ordinal).ToArray();
        Assert.Equal(new[] { new KeyValuePair<string, string?>("module:index", "1.0.0.0"), new("module:reviews", "2.0.0.0") }, versions);
    }

    private static string BrokenIndex(bool corrupt)
    {
        var root = ServerProcess.CopyModules(Path.Combine(ServerProcess.FixtureRoot, "modules"));
        var path = Path.Combine(root, "index", "PrivateLib.dll");
        if (corrupt) File.WriteAllBytes(path, [1, 2, 3]); else File.Delete(path);
        return root;
    }

    private static void ApplyDefect(string root, string defect)
    {
        ServerProcess.ChangeManifest(root, "index", manifest =>
        {
            switch (defect)
            {
                case "contract": manifest["contractApi"] = 2; break;
                case "requires":
                case "cycle": manifest["requires"] = new System.Text.Json.Nodes.JsonArray("reviews"); break;
                case "id": manifest["id"] = "wrong"; break;
                case "path": manifest["entryAssembly"] = "../Epic.Modules.Index.dll"; break;
                case "assembly": File.Delete(Path.Combine(root, "index", "Epic.Modules.Index.dll")); break;
                default: throw new ArgumentOutOfRangeException(nameof(defect));
            }
        });
        if (defect == "cycle") ServerProcess.ChangeManifest(root, "reviews", manifest => manifest["requires"] = new System.Text.Json.Nodes.JsonArray("index"));
    }
}
