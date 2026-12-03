using System.Reflection;
using System.Xml.Linq;
using Epic.Configuration;
using Epic.Connectors.Ado.Settings;
using Epic.Modules.Workspace;
using Epic.Testing;

namespace Epic.Architecture.Tests;

[Property("Requirement", "owner-settings-storage")]
public sealed class ConfigurationBoundaryTests
{
    private static Assembly Sut => typeof(ConfigurationCatalog).Assembly;

    [Test]
    public async Task SharedConfiguration_HasNoOwnerModelStorageOrTransportDependencies()
    {
        // Arrange

        // Act
        Assembly shared = Sut;

        // Assert
        await Assert.That(typeof(IConfigurationOwner).Assembly).IsSameReferenceAs(shared);
        await Assert.That(typeof(IConfigurationStorage).Assembly).IsSameReferenceAs(shared);
        await Assert.That(typeof(ConfigurationSpec).Assembly).IsSameReferenceAs(shared);
        foreach (AssemblyName reference in shared.GetReferencedAssemblies())
        {
            await Assert.That(reference.Name!).StartsWith("System.", StringComparison.Ordinal);
        }
        await Assert.That(typeof(AdoSettings).Assembly).IsNotSameReferenceAs(shared);
        await Assert.That(typeof(SettingsTools).Assembly.GetName().Name).IsEqualTo("Epic.Modules.Workspace");
        await Assert.That(System.Reflection.Assembly.Load("Epic.Mcp.Host").GetExportedTypes()).DoesNotContain(type => type.Name is "SettingsTools" or "ConfigurationCatalog");
    }

    [Test]
    public async Task ProductionProjects_UseOneConfigurationBoundary()
    {
        // Arrange

        // Act
        var source = Path.Combine(RepositoryPaths.Root, "src");

        // Assert
        foreach (var project in Directory.EnumerateFiles(source, "*.csproj", SearchOption.AllDirectories))
        {
            await Assert.That(XDocument.Load(project).Descendants("ProjectReference")).DoesNotContain(reference => ((string?)reference.Attribute("Include"))?.Contains("Epic.Settings.Contracts", StringComparison.Ordinal) == true);
        }

        var configuration = XDocument.Load(Path.Combine(source, "Epic.Configuration", "Epic.Configuration.csproj"));
        await Assert.That(configuration.Descendants("ProjectReference")).IsEmpty();
        await Assert.That(configuration.Descendants("PackageReference")).IsEmpty();
    }
}
