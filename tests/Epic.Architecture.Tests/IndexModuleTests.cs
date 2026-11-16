using System.Reflection;
using System.Runtime.CompilerServices;
using System.Xml.Linq;
using Epic.Index;
using Epic.Mcp;
using Epic.Modules.Index;
using Epic.Testing;
using ModelContextProtocol.Server;
using Xunit;

namespace Epic.Architecture.Tests;

[Trait("Requirement", "index-module")]
public sealed class IndexModuleTests
{
    [Fact]
    public void EntryPoint_OwnsTheModuleWithoutASecondModuleInTheFeatureLibrary()
    {
        Assembly entryAssembly = typeof(IndexModule).Assembly;
        Assert.Equal("Epic.Modules.Index", entryAssembly.GetName().Name);
        Assert.Equal(typeof(IndexModule), Assert.Single(entryAssembly.GetTypes(),
            type => typeof(IMcpModule).IsAssignableFrom(type)));

        var featureAssembly = Assembly.Load("Epic.Index");
        Assert.DoesNotContain(featureAssembly.GetTypes(), type => typeof(IMcpModule).IsAssignableFrom(type));
        Assert.DoesNotContain(featureAssembly.GetReferencedAssemblies(),
            reference => reference.Name is "Epic.Modules.Index" or "Epic.Index.Data.Sql" or "Epic.Infra.Sqlite" or "Epic.Mcp" or "ModelContextProtocol");
    }

    [Fact]
    public void FeatureAssembly_ExposesItsContractsWithoutFriendAssemblies()
    {
        Assembly featureAssembly = typeof(IndexDocuments).Assembly;
        Assert.Empty(featureAssembly.GetCustomAttributes<InternalsVisibleToAttribute>());
        Assert.True(typeof(IIndexDocumentStore).IsPublic);
        // The SQL adapter publishes its data model and its registration only; stores, rows and the context stay internal.
        Assert.Equal(new[] { "IndexDataModel", "IndexSqlRegistration" },
            Assembly.Load("Epic.Index.Data.Sql").GetExportedTypes().Select(type => type.Name).Order(StringComparer.Ordinal));
    }

    [Fact]
    public void ModuleAssembly_OwnsReaderResourcesInsteadOfTheFeatureLibrary()
    {
        Assert.Equal(new[] { "index.html", "mermaid.js" },
            typeof(IndexModule).Assembly.GetManifestResourceNames().Order(StringComparer.Ordinal));
        Assert.Empty(Assembly.Load("Epic.Index").GetManifestResourceNames());
    }

    [Fact]
    public void ModuleAssembly_OwnsEveryIndexToolDefinition()
    {
        static IEnumerable<MethodInfo> ToolMethods(Assembly assembly) => assembly.GetTypes()
            .SelectMany(type => type.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly))
            .Where(method => method.GetCustomAttribute<McpServerToolAttribute>() is not null);

        MethodInfo[] methods = ToolMethods(typeof(IndexModule).Assembly).ToArray();
        Assert.Contains(methods, method => method.GetCustomAttribute<McpServerToolAttribute>()!.Name == "index_open");
        Assert.Contains(methods, method => method.GetCustomAttribute<McpServerToolAttribute>()!.Name == "index_upload");
        Assert.Contains(methods, method => method.GetCustomAttribute<McpServerToolAttribute>()!.Name == "index_dossier_save");
        Assert.Equal(new IndexModule().Features.Where(feature => feature.Kind == "tool").Select(feature => feature.Name).Order(StringComparer.Ordinal),
            methods.Select(method => method.GetCustomAttribute<McpServerToolAttribute>()!.Name).Order(StringComparer.Ordinal));
        Assert.Empty(ToolMethods(Assembly.Load("Epic.Index")));
    }

    [Fact]
    public void FeatureProject_DoesNotBuildTheFrontendOrReferenceTheMcpSdk()
    {
        var project = XDocument.Load(Path.Combine(RepositoryPaths.Root, "src", "Epic.Index", "Epic.Index.csproj"));
        Assert.Empty(project.Descendants("EmbeddedResource"));
        Assert.DoesNotContain(project.Descendants("Exec"),
            command => ((string?)command.Attribute("Command"))?.Contains("npm", StringComparison.OrdinalIgnoreCase) == true);
        Assert.DoesNotContain(project.Descendants("PackageReference"),
            reference => ((string?)reference.Attribute("Include"))?.StartsWith("ModelContextProtocol", StringComparison.Ordinal) == true);
    }
}
