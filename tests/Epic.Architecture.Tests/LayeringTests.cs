using System.Reflection;
using System.Runtime.CompilerServices;
using System.Xml.Linq;
using Epic.Testing;

namespace Epic.Architecture.Tests;

/// <summary>
/// Protects dependency direction without freezing file names or implementation text.
/// </summary>
[Property("Requirement", "project-boundaries")]
public sealed class LayeringTests
{
    private static string Sut => RepositoryPaths.Root;

    private static readonly HashSet<string> s_testAssemblies = TestAssemblyNames();

    /// <summary>
    /// Keeps aggregate rules independent of application, adapter and transport code.
    /// </summary>
    [Test]
    public async Task DomainProjects_DoNotDependOnOtherProjectsOrPackages()
    {
        // Arrange

        // Act
        string[] projects = SourceProjects()
            .Where(project => project.EndsWith(".Domain", StringComparison.Ordinal))
            .ToArray();

        // Assert
        await Assert.That(projects).IsNotEmpty();
        foreach (string project in projects)
        {
            await Assert.That(ProjectDependencies(project)).IsEmpty();
            await Assert.That(Dependencies(project, "PackageReference")).IsEmpty();
        }
    }

    /// <summary>
    /// Keeps feature workflows behind their own domain and published boundaries.
    /// </summary>
    [Test]
    [Arguments("Epic.Workspace")]
    [Arguments("Epic.Reviews")]
    [Arguments("Epic.Index")]
    [Arguments("Epic.Designer")]
    public async Task FeatureProjects_DoNotDependOnAdaptersOrOtherFeatureImplementations(string project)
    {
        // Arrange

        // Act
        IEnumerable<string> dependencies = ProjectDependencies(project);

        // Assert
        foreach (var dependency in dependencies)
        {
            await Assert.That(dependency.EndsWith(".Contracts", StringComparison.Ordinal)
                || dependency == project + ".Domain").IsTrue().Because($"{project} depends on implementation {dependency} instead of its domain or a published boundary.");
        }
    }

    /// <summary>
    /// Prevents catalog consumers from loading Workspace's private aggregate or storage model.
    /// </summary>
    [Test]
    [Arguments("Epic.Reviews")]
    [Arguments("Epic.Index")]
    [Arguments("Epic.Reviews.Data.Sql")]
    [Arguments("Epic.Index.Data.Sql")]
    [Arguments("Epic.Designer")]
    [Arguments("Epic.Designer.Data.Sql")]
    [Arguments("Epic.Modules.Designer")]
    public async Task CatalogConsumers_DoNotReferenceWorkspaceImplementationProjects(string project)
    {
        // Arrange

        // Act
        IEnumerable<string> actual = ProjectDependencies(project);

        // Assert
        await Assert.That(actual).DoesNotContain(dependency =>
            dependency.StartsWith("Epic.Workspace", StringComparison.Ordinal)
            && dependency != "Epic.Workspace.Contracts");
    }

    /// <summary>
    /// Lets consumers share contracts without inheriting implementation dependencies.
    /// </summary>
    [Test]
    public async Task SharedContracts_DoNotPullInDomainModelsAdaptersOrProtocols()
    {
        // Arrange

        // Act
        string[] projects = SourceProjects()
            .Where(project => project.EndsWith(".Contracts", StringComparison.Ordinal))
            .ToArray();

        // Assert
        await Assert.That(projects).IsNotEmpty();
        foreach (string project in projects)
        {
            foreach (var dependency in ProjectDependencies(project))
            {
                await Assert.That(dependency).EndsWith(".Contracts", StringComparison.Ordinal);
            }
            await Assert.That(Dependencies(project, "PackageReference")).IsEmpty();
        }
    }

    /// <summary>
    /// Keeps concrete selection in the outer composition root.
    /// </summary>
    [Test]
    public async Task Host_ReferencesModuleEntryPointsRatherThanTheirAdapters()
    {
        // Arrange

        // Act
        IEnumerable<string> dependencies = ProjectDependencies("Epic.Mcp.Host");

        // Assert
        foreach (var dependency in dependencies)
        {
            await Assert.That(dependency.StartsWith("Epic.Modules.", StringComparison.Ordinal)
                || dependency.EndsWith(".Contracts", StringComparison.Ordinal)
                || dependency is "Epic.Mcp" or "Epic.Configuration").IsTrue().Because($"The host references adapter {dependency} instead of composing its module.");
        }
    }

    /// <summary>
    /// Keeps infrastructure reusable without bringing in the executable or deployment model.
    /// </summary>
    [Test]
    public async Task Adapters_DoNotDependOnTheHostModuleEntrypointsOrDeployment()
    {
        // Arrange

        // Act
        string[] projects = SourceProjects()
            .Where(project => project.Contains(".Data.", StringComparison.Ordinal)
                || project.StartsWith("Epic.Infra.", StringComparison.Ordinal)
                || project.StartsWith("Epic.Connectors.", StringComparison.Ordinal))
            .ToArray();

        // Assert
        await Assert.That(projects).IsNotEmpty();
        foreach (string project in projects)
        {
            await Assert.That(ProjectDependencies(project)).DoesNotContain(dependency =>
                dependency.StartsWith("Epic.Modules.", StringComparison.Ordinal)
                || dependency is "Epic.Mcp.Host" or "Epic.Database.Migrations");
        }
    }

    /// <summary>
    /// Stops SQL adapters from constructing another module's persistence implementation.
    /// </summary>
    [Test]
    [Arguments("Epic.Index.Data.Sql")]
    [Arguments("Epic.Reviews.Data.Sql")]
    [Arguments("Epic.Workspace.Data.Sql")]
    [Arguments("Epic.Designer.Data.Sql")]
    public async Task SqlAdapters_DoNotReferenceAnotherOwnersSqlProject(string project)
    {
        // Arrange

        // Act
        IEnumerable<string> actual = ProjectDependencies(project);

        // Assert
        await Assert.That(actual).DoesNotContain(dependency =>
            dependency.Contains(".Data.Sql", StringComparison.Ordinal) && dependency != project);
    }

    /// <summary>
    /// Keeps provider access with Workspace, which owns the provider connections. Designer reads hosted
    /// repositories and work items through Workspace contracts only.
    /// </summary>
    [Test]
    [Arguments("Epic.Designer")]
    [Arguments("Epic.Designer.Data.Sql")]
    [Arguments("Epic.Modules.Designer")]
    public async Task Designer_LeavesProviderAccessToWorkspace(string project)
    {
        // Arrange

        // Act
        IEnumerable<string> actual = ProjectDependencies(project);

        // Assert
        await Assert.That(actual).DoesNotContain(dependency =>
            dependency.StartsWith("Epic.Connectors.", StringComparison.Ordinal) || dependency.EndsWith(".Data.Providers", StringComparison.Ordinal));
    }

    /// <summary>
    /// Keeps the Workspace provider adapters behind the published Workspace boundary, wired by the Workspace module.
    /// </summary>
    [Test]
    public async Task WorkspaceProviderAdapters_DependOnContractsAndConnectorsOnly()
    {

        // Act
        // Arrange
        // Assert
        foreach (var dependency in ProjectDependencies("Epic.Workspace.Data.Providers"))
        {
            await Assert.That(dependency == "Epic.Workspace.Contracts" || dependency.StartsWith("Epic.Connectors.", StringComparison.Ordinal)).IsTrue().Because($"Epic.Workspace.Data.Providers depends on {dependency}.");
        }
        await Assert.That(Dependencies("Epic.Workspace.Data.Providers", "PackageReference")).IsEmpty();
        await Assert.That(ProjectDependencies("Epic.Modules.Workspace")).Contains("Epic.Workspace.Data.Providers");
    }

    /// <summary>
    /// Includes every production project so new assemblies cannot silently opt out of encapsulation checks.
    /// </summary>
    public static IEnumerable<string> ProductionAssemblies() =>
        SourceProjects().Order(StringComparer.Ordinal);

    /// <summary>
    /// Allows tests to access internals without allowing friend access between production assemblies.
    /// </summary>
    /// <param name="assemblyName">A production assembly built from the current source project inventory.</param>
    /// <remarks>Reads compiled metadata, including attributes generated by project configuration. It does not depend on AssemblyInfo file names.</remarks>
    [Test]
    [Property("Requirement", "assembly-boundaries")]
    [MethodDataSource(nameof(ProductionAssemblies))]
    public async Task Assembly_ProductionProject_GrantsFriendAccessOnlyToTestProjects(string assemblyName)
    {
        // Arrange

        // Act
        var assembly = System.Reflection.Assembly.Load(assemblyName);

        // Assert
        foreach (InternalsVisibleToAttribute friend in assembly.GetCustomAttributes<InternalsVisibleToAttribute>())
        {
            await Assert.That(IsTestFriend(friend)).IsTrue().Because($"{assemblyName} grants friend access to non-test assembly {friend.AssemblyName}.");
        }
    }

    [Test]
    [Arguments("Epic.ContractTests", true)]
    [Arguments("Epic.Reviews.Tests", true)]
    [Arguments("Epic.Database.Migrations", false)]
    [Arguments("Epic.CompositionHost", false)]
    [Arguments("Unknown.Tests", false)]
    public async Task FriendAccess_RequiresAnActualTestProject(string assemblyName, bool isTestProject)
    {
        // Arrange

        // Act
        var actual = IsTestFriend(new InternalsVisibleToAttribute(assemblyName));

        // Assert
        await Assert.That(actual).IsEqualTo(isTestProject);
    }

    private static bool IsTestFriend(InternalsVisibleToAttribute friend) =>
        new AssemblyName(friend.AssemblyName).Name is { } name && s_testAssemblies.Contains(name);

    private static HashSet<string> TestAssemblyNames()
    {
        var names = Directory.EnumerateFiles(Path.Combine(Sut, "tests"), "*.csproj", SearchOption.AllDirectories)
            .Where(IsDeclaredTestProject)
            .Select(path => Path.GetFileNameWithoutExtension(path))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        // Projects in this repository use their project file name as the assembly name.
        names.ExceptWith(SourceProjects());
        return names;
    }

    private static bool IsDeclaredTestProject(string path)
    {
        XElement[] properties = XDocument.Load(path).Root!.Elements("PropertyGroup").Elements("IsTestProject").ToArray();
        return properties is [var property]
            && property.Parent!.Attribute("Condition") is null
            && property.Attribute("Condition") is null
            && string.Equals(property.Value.Trim(), "true", StringComparison.OrdinalIgnoreCase);
    }

    private static IEnumerable<string> SourceProjects() =>
        Directory.EnumerateFiles(Path.Combine(Sut, "src"), "*.csproj", SearchOption.AllDirectories)
            .Select(path => Path.GetFileNameWithoutExtension(path));

    private static IEnumerable<string> ProjectDependencies(string project) =>
        Dependencies(project, "ProjectReference").Select(path => Path.GetFileNameWithoutExtension(path.Replace('\\', '/')));

    private static IEnumerable<string> Dependencies(string project, string referenceKind) =>
        XDocument.Load(Path.Combine(Sut, "src", project, project + ".csproj"))
            .Descendants(referenceKind)
            .Select(reference => (string)reference.Attribute("Include")!);
}
