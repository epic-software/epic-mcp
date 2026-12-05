using System.Reflection;
using System.Xml.Linq;
using Epic.Index;
using Epic.Mcp;
using Epic.Modules.Index;
using Epic.Testing;
using ModelContextProtocol.Server;

namespace Epic.Architecture.Tests;

[Property("Requirement", "index-module")]
public sealed class IndexModuleTests
{
    private static Assembly Sut => typeof(IndexModule).Assembly;

    [Test]
    public async Task EntryPoint_OwnsTheModuleWithoutASecondModuleInTheFeatureLibrary()
    {
        // Arrange
        Assembly entryAssembly = Sut;

        // Act
        var actual = entryAssembly.GetName().Name;

        // Assert
        await Assert.That(actual).IsEqualTo("Epic.Modules.Index");
        await Assert.That(entryAssembly.GetTypes().Where(type => typeof(IMcpModule).IsAssignableFrom(type)).Single()).IsEqualTo(typeof(IndexModule));

        var featureAssembly = System.Reflection.Assembly.Load("Epic.Index");
        await Assert.That(featureAssembly.GetTypes()).DoesNotContain(type => typeof(IMcpModule).IsAssignableFrom(type));
        await Assert.That(featureAssembly.GetReferencedAssemblies()).DoesNotContain(reference => reference.Name is "Epic.Modules.Index" or "Epic.Index.Data.Sql" or "Epic.Infra.Sqlite" or "Epic.Mcp" or "ModelContextProtocol");
    }

    [Test]
    public async Task FeatureAssembly_ExposesOnlyItsIntendedContracts()
    {
        // Arrange

        // Act
        var actual = typeof(IIndexDocumentStore).IsPublic;

        // Assert
        await Assert.That(actual).IsTrue();
        // The SQL adapter publishes its data model and its registration only; stores, rows and the context stay internal.
        await Assert.That(System.Reflection.Assembly.Load("Epic.Index.Data.Sql").GetExportedTypes().Select(type => type.Name).Order(StringComparer.Ordinal)).IsEquivalentTo(new[] { "IndexDataModel", "IndexSqlRegistration" }, CollectionOrdering.Matching);
    }

    [Test]
    public async Task ModuleAssembly_OwnsReaderResourcesInsteadOfTheFeatureLibrary()
    {
        // Arrange

        // Act
        IOrderedEnumerable<string> actual = Sut.GetManifestResourceNames().Order(StringComparer.Ordinal);

        // Assert
        // Workspace serves the one diagram renderer, so the reader is the only asset the Index module carries.
        await Assert.That(actual).IsEquivalentTo(new[] { "index.html" }, CollectionOrdering.Matching);
        await Assert.That(System.Reflection.Assembly.Load("Epic.Index").GetManifestResourceNames()).IsEmpty();
    }

    [Test]
    public async Task ModuleAssembly_OwnsEveryIndexToolDefinition()
    {
        // Arrange
        static IEnumerable<MethodInfo> ToolMethods(Assembly assembly) => assembly.GetTypes()
            .SelectMany(type => type.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly))
            .Where(method => method.GetCustomAttribute<McpServerToolAttribute>() is not null);

        // Act
        MethodInfo[] methods = ToolMethods(Sut).ToArray();

        // Assert
        await Assert.That(methods).Contains(method => method.GetCustomAttribute<McpServerToolAttribute>()!.Name == "index_catalog");
        await Assert.That(methods).Contains(method => method.GetCustomAttribute<McpServerToolAttribute>()!.Name == "index_upload");
        await Assert.That(methods).Contains(method => method.GetCustomAttribute<McpServerToolAttribute>()!.Name == "index_dossier_save");
        await Assert.That(methods.Select(method => method.GetCustomAttribute<McpServerToolAttribute>()!.Name!).Order(StringComparer.Ordinal)).IsEquivalentTo(new IndexModule().Features.Where(feature => feature.Kind == "tool").Select(feature => feature.Name).Order(StringComparer.Ordinal), CollectionOrdering.Matching);
        await Assert.That(ToolMethods(System.Reflection.Assembly.Load("Epic.Index"))).IsEmpty();
    }

    [Test]
    public async Task FeatureProject_DoesNotBuildTheFrontendOrReferenceTheMcpSdk()
    {
        // Arrange
        var project = XDocument.Load(Path.Combine(RepositoryPaths.Root, "src", "Epic.Index", "Epic.Index.csproj"));

        // Act
        IEnumerable<XElement> actual = project.Descendants("EmbeddedResource");

        // Assert
        await Assert.That(actual).IsEmpty();
        await Assert.That(project.Descendants("Exec")).DoesNotContain(command => ((string?)command.Attribute("Command"))?.Contains("npm", StringComparison.OrdinalIgnoreCase) == true);
        await Assert.That(project.Descendants("PackageReference")).DoesNotContain(reference => ((string?)reference.Attribute("Include"))?.StartsWith("ModelContextProtocol", StringComparison.Ordinal) == true);
    }
}
