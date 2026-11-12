using Epic.Configuration;
using Epic.Connectors.Ado.Settings;
using Epic.Modules.Workspace;
using System.Reflection;
using System.Xml.Linq;
using Xunit;

namespace Epic.Architecture.Tests;

[Trait("Requirement", "owner-settings-storage")]
public sealed class ConfigurationBoundaryTests
{
    [Fact]
    public void SharedConfiguration_HasNoOwnerModelStorageOrTransportDependencies()
    {
        var shared = typeof(ConfigurationCatalog).Assembly;
        Assert.Same(shared, typeof(IConfigurationOwner).Assembly);
        Assert.Same(shared, typeof(IConfigurationStorage).Assembly);
        Assert.Same(shared, typeof(ConfigurationSpec).Assembly);
        Assert.All(shared.GetReferencedAssemblies(), reference => Assert.StartsWith("System.", reference.Name!, StringComparison.Ordinal));
        Assert.NotSame(shared, typeof(AdoSettings).Assembly);
        Assert.Equal("Epic.Modules.Workspace", typeof(SettingsTools).Assembly.GetName().Name);
        Assert.DoesNotContain(Assembly.Load("Epic.Mcp.Host").GetExportedTypes(), type => type.Name is "SettingsTools" or "ConfigurationCatalog");
    }

    [Fact]
    public void ProductionProjects_UseOneConfigurationBoundary()
    {
        var source = Path.Combine(ServerProcess.Repository, "src");
        Assert.False(File.Exists(Path.Combine(source, "Epic.Settings.Contracts", "Epic.Settings.Contracts.csproj")));
        Assert.False(File.Exists(Path.Combine(source, "Epic.Configuration", "InstallationDefaults.cs")));
        foreach (var project in Directory.EnumerateFiles(source, "*.csproj", SearchOption.AllDirectories))
            Assert.DoesNotContain(XDocument.Load(project).Descendants("ProjectReference"),
                reference => ((string?)reference.Attribute("Include"))?.Contains("Epic.Settings.Contracts", StringComparison.Ordinal) == true);
        var configuration = XDocument.Load(Path.Combine(source, "Epic.Configuration", "Epic.Configuration.csproj"));
        Assert.Empty(configuration.Descendants("ProjectReference"));
        Assert.Empty(configuration.Descendants("PackageReference"));
    }
}
