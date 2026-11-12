using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Xml.Linq;
using Epic.Mcp;
using Epic.Modules.Workspace;
using Epic.Workspace;
using ModelContextProtocol.Server;
using Xunit;

namespace Epic.Architecture.Tests;

[Trait("Requirement", "workspace-module")]
public sealed class WorkspaceModuleTests
{
    [Fact]
    public void DomainAssembly_KeepsAggregateMutationInsideItsBoundary()
    {
        Assert.Empty(typeof(Epic.Workspace.Domain.Workspace).Assembly.GetCustomAttributes<InternalsVisibleToAttribute>());
    }

    [Fact]
    public void SqlAdapter_KeepsStorageTypesPrivateWithoutFriendAssemblies()
    {
        var adapter = typeof(Epic.Workspace.Data.Sql.WorkspaceDataModel).Assembly;
        Assert.Empty(adapter.GetCustomAttributes<InternalsVisibleToAttribute>());
        Assert.DoesNotContain(adapter.GetExportedTypes(), type => type.Name.EndsWith("Row", StringComparison.Ordinal)
            || type.Name is "WorkspaceDbContext" or "SqliteDefinitionStorageService" or "SqliteWorkspaceRegistrationStorageService");
    }

    [Fact]
    public void EntryPoint_OwnsTheModuleWithoutAnInnerModuleInTheFeatureLibrary()
    {
        var module = typeof(WorkspaceModule).Assembly;
        Assert.Equal("Epic.Modules.Workspace", module.GetName().Name);
        Assert.Equal(typeof(WorkspaceModule), Assert.Single(module.GetTypes(),
            type => typeof(IMcpModule).IsAssignableFrom(type)));

        var feature = typeof(WorkspaceRegistration).Assembly;
        Assert.DoesNotContain(feature.GetTypes(), type => typeof(IMcpModule).IsAssignableFrom(type));
        Assert.DoesNotContain(feature.GetReferencedAssemblies(), reference => reference.Name is
            "Epic.Modules.Workspace" or "Epic.Workspace.Data.Sql" or "Epic.Infra.Sqlite" or "Epic.Mcp");

        using var manifest = JsonDocument.Parse(File.ReadAllText(Path.Combine(ServerProcess.Repository,
            "src", "Epic.Modules.Workspace", "module.json")));
        Assert.Equal("Epic.Modules.Workspace.dll", manifest.RootElement.GetProperty("entryAssembly").GetString());
        Assert.Equal(typeof(WorkspaceModule).FullName, manifest.RootElement.GetProperty("entryType").GetString());
    }

    [Fact]
    public void FeatureLibrary_CanBeConsumedWithoutModuleTransportOrFrontendDependencies()
    {
        static IEnumerable<MethodInfo> ToolMethods(Assembly assembly) => assembly.GetTypes()
            .SelectMany(type => type.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly))
            .Where(method => method.GetCustomAttribute<McpServerToolAttribute>() is not null);

        var feature = typeof(WorkspaceRegistration).Assembly;
        Assert.Empty(feature.GetCustomAttributes<InternalsVisibleToAttribute>());
        Assert.Empty(ToolMethods(feature));
        Assert.Empty(feature.GetManifestResourceNames());
        var project = XDocument.Load(Path.Combine(ServerProcess.Repository, "src", "Epic.Workspace", "Epic.Workspace.csproj"));
        Assert.Empty(project.Descendants("EmbeddedResource"));
        Assert.DoesNotContain(project.Descendants("Exec"),
            command => ((string?)command.Attribute("Command"))?.Contains("npm", StringComparison.OrdinalIgnoreCase) == true);
        Assert.DoesNotContain(project.Descendants("PackageReference"),
            reference => ((string?)reference.Attribute("Include"))?.StartsWith("ModelContextProtocol", StringComparison.Ordinal) == true);
    }

    [Fact]
    public void Solution_GroupsAllRenamedWorkspaceLibrariesUnderModulesWorkspace()
    {
        var solution = XDocument.Load(Path.Combine(ServerProcess.Repository, "Epic.slnx"));
        var folder = Assert.Single(solution.Descendants("Folder"),
            item => (string?)item.Attribute("Name") == "/src/modules/workspace/");
        var expected = new[] { "Epic.Workspace", "Epic.Workspace.Domain", "Epic.Workspace.Data.Sql", "Epic.Modules.Workspace" };
        Assert.Equal(expected.Order(StringComparer.Ordinal), folder.Elements("Project")
            .Select(project => Path.GetFileNameWithoutExtension((string)project.Attribute("Path")!)).Order(StringComparer.Ordinal));
        Assert.DoesNotContain(solution.Descendants("Project"), project =>
            ((string)project.Attribute("Path")!).Contains("Labs.Workspace", StringComparison.Ordinal)
            || ((string)project.Attribute("Path")!).Contains("Workspace.Package", StringComparison.Ordinal));
    }
}
