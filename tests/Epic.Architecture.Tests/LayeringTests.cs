using System.Reflection;
using System.Runtime.CompilerServices;
using System.Xml.Linq;
using Epic.Testing;
using Xunit;

namespace Epic.Architecture.Tests;

/// <summary>
/// Protects dependency direction without freezing file names or implementation text.
/// </summary>
[Trait("Requirement", "project-boundaries")]
public sealed class LayeringTests
{
    private static readonly HashSet<string> s_testAssemblies = TestAssemblyNames();

    /// <summary>
    /// Keeps aggregate rules independent of application, adapter and transport code.
    /// </summary>
    [Fact]
    public void DomainProjects_DoNotDependOnOtherProjectsOrPackages()
    {
        string[] projects = SourceProjects()
            .Where(project => project.EndsWith(".Domain", StringComparison.Ordinal))
            .ToArray();

        Assert.NotEmpty(projects);
        foreach (string project in projects)
        {
            Assert.Empty(ProjectDependencies(project));
            Assert.Empty(Dependencies(project, "PackageReference"));
        }
    }

    /// <summary>
    /// Keeps feature workflows behind their own domain and published boundaries.
    /// </summary>
    [Theory]
    [InlineData("Epic.Workspace")]
    [InlineData("Epic.Reviews")]
    [InlineData("Epic.Index")]
    [InlineData("Epic.Designer")]
    public void FeatureProjects_DoNotDependOnAdaptersOrOtherFeatureImplementations(string project)
    {
        Assert.All(ProjectDependencies(project), dependency =>
            Assert.True(dependency.EndsWith(".Contracts", StringComparison.Ordinal)
                || dependency == project + ".Domain",
                $"{project} depends on implementation {dependency} instead of its domain or a published boundary."));
    }

    /// <summary>
    /// Prevents catalog consumers from loading Workspace's private aggregate or storage model.
    /// </summary>
    [Theory]
    [InlineData("Epic.Reviews")]
    [InlineData("Epic.Index")]
    [InlineData("Epic.Reviews.Data.Sql")]
    [InlineData("Epic.Index.Data.Sql")]
    [InlineData("Epic.Designer")]
    [InlineData("Epic.Designer.Data.Sql")]
    [InlineData("Epic.Modules.Designer")]
    public void CatalogConsumers_DoNotReferenceWorkspaceImplementationProjects(string project)
    {
        Assert.DoesNotContain(ProjectDependencies(project), dependency =>
            dependency.StartsWith("Epic.Workspace", StringComparison.Ordinal)
            && dependency != "Epic.Workspace.Contracts");
    }

    /// <summary>
    /// Lets consumers share contracts without inheriting implementation dependencies.
    /// </summary>
    [Fact]
    public void SharedContracts_DoNotPullInDomainModelsAdaptersOrProtocols()
    {
        string[] projects = SourceProjects()
            .Where(project => project.EndsWith(".Contracts", StringComparison.Ordinal))
            .ToArray();

        Assert.NotEmpty(projects);
        foreach (string project in projects)
        {
            Assert.All(ProjectDependencies(project), dependency =>
                Assert.EndsWith(".Contracts", dependency, StringComparison.Ordinal));
            Assert.Empty(Dependencies(project, "PackageReference"));
        }
    }

    /// <summary>
    /// Keeps concrete selection in the outer composition root.
    /// </summary>
    [Fact]
    public void Host_ReferencesModuleEntryPointsRatherThanTheirAdapters()
    {
        Assert.All(ProjectDependencies("Epic.Mcp.Host"), dependency =>
            Assert.True(dependency.StartsWith("Epic.Modules.", StringComparison.Ordinal)
                || dependency.EndsWith(".Contracts", StringComparison.Ordinal)
                || dependency is "Epic.Mcp" or "Epic.Configuration",
                $"The host references adapter {dependency} instead of composing its module."));
    }

    /// <summary>
    /// Keeps infrastructure reusable without bringing in the executable or deployment model.
    /// </summary>
    [Fact]
    public void Adapters_DoNotDependOnTheHostModuleEntrypointsOrDeployment()
    {
        string[] projects = SourceProjects()
            .Where(project => project.Contains(".Data.", StringComparison.Ordinal)
                || project.StartsWith("Epic.Infra.", StringComparison.Ordinal)
                || project.StartsWith("Epic.Connectors.", StringComparison.Ordinal))
            .ToArray();

        Assert.NotEmpty(projects);
        foreach (string project in projects)
        {
            Assert.DoesNotContain(ProjectDependencies(project), dependency =>
                dependency.StartsWith("Epic.Modules.", StringComparison.Ordinal)
                || dependency is "Epic.Mcp.Host" or "Epic.Database.Migrations");
        }
    }

    /// <summary>
    /// Stops SQL adapters from constructing another module's persistence implementation.
    /// </summary>
    [Theory]
    [InlineData("Epic.Index.Data.Sql")]
    [InlineData("Epic.Reviews.Data.Sql")]
    [InlineData("Epic.Workspace.Data.Sql")]
    [InlineData("Epic.Designer.Data.Sql")]
    public void SqlAdapters_DoNotReferenceAnotherOwnersSqlProject(string project)
    {
        Assert.DoesNotContain(ProjectDependencies(project), dependency =>
            dependency.Contains(".Data.Sql", StringComparison.Ordinal) && dependency != project);
    }

    /// <summary>
    /// Keeps provider access with Workspace, which owns the provider connections. Designer reads hosted
    /// repositories and work items through Workspace contracts only.
    /// </summary>
    [Theory]
    [InlineData("Epic.Designer")]
    [InlineData("Epic.Designer.Data.Sql")]
    [InlineData("Epic.Modules.Designer")]
    public void Designer_LeavesProviderAccessToWorkspace(string project)
    {
        Assert.DoesNotContain(ProjectDependencies(project), dependency =>
            dependency.StartsWith("Epic.Connectors.", StringComparison.Ordinal) || dependency.EndsWith(".Data.Providers", StringComparison.Ordinal));
    }

    /// <summary>
    /// Keeps the Workspace provider adapters behind the published Workspace boundary, wired by the Workspace module.
    /// </summary>
    [Fact]
    public void WorkspaceProviderAdapters_DependOnContractsAndConnectorsOnly()
    {
        Assert.All(ProjectDependencies("Epic.Workspace.Data.Providers"), dependency =>
            Assert.True(dependency == "Epic.Workspace.Contracts" || dependency.StartsWith("Epic.Connectors.", StringComparison.Ordinal),
                $"Epic.Workspace.Data.Providers depends on {dependency}."));
        Assert.Empty(Dependencies("Epic.Workspace.Data.Providers", "PackageReference"));
        Assert.Contains("Epic.Workspace.Data.Providers", ProjectDependencies("Epic.Modules.Workspace"));
    }

    /// <summary>
    /// Includes every production project so new assemblies cannot silently opt out of encapsulation checks.
    /// </summary>
    public static IEnumerable<object[]> ProductionAssemblies =>
        SourceProjects().Order(StringComparer.Ordinal).Select(name => new object[] { name });

    /// <summary>
    /// Allows tests to access internals without allowing friend access between production assemblies.
    /// </summary>
    /// <param name="assemblyName">A production assembly built from the current source project inventory.</param>
    /// <remarks>Reads compiled metadata, including attributes generated by project configuration. It does not depend on AssemblyInfo file names.</remarks>
    [Theory]
    [Trait("Requirement", "assembly-boundaries")]
    [MemberData(nameof(ProductionAssemblies))]
    public void Assembly_ProductionProject_GrantsFriendAccessOnlyToTestProjects(string assemblyName)
    {
        var assembly = Assembly.Load(assemblyName);

        Assert.All(assembly.GetCustomAttributes<InternalsVisibleToAttribute>(), friend =>
            Assert.True(IsTestFriend(friend), $"{assemblyName} grants friend access to non-test assembly {friend.AssemblyName}."));
    }

    [Theory]
    [InlineData("Epic.ContractTests", true)]
    [InlineData("Epic.Reviews.Tests", true)]
    [InlineData("Epic.Database.Migrations", false)]
    [InlineData("Epic.CompositionHost", false)]
    [InlineData("Unknown.Tests", false)]
    public void FriendAccess_RequiresAnActualTestProject(string assemblyName, bool isTestProject)
    {
        Assert.Equal(isTestProject, IsTestFriend(new InternalsVisibleToAttribute(assemblyName)));
    }

    private static bool IsTestFriend(InternalsVisibleToAttribute friend) =>
        new AssemblyName(friend.AssemblyName).Name is { } name && s_testAssemblies.Contains(name);

    private static HashSet<string> TestAssemblyNames()
    {
        var names = Directory.EnumerateFiles(Path.Combine(RepositoryPaths.Root, "tests"), "*.csproj", SearchOption.AllDirectories)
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
        Directory.EnumerateFiles(Path.Combine(RepositoryPaths.Root, "src"), "*.csproj", SearchOption.AllDirectories)
            .Select(path => Path.GetFileNameWithoutExtension(path));

    private static IEnumerable<string> ProjectDependencies(string project) =>
        Dependencies(project, "ProjectReference").Select(path => Path.GetFileNameWithoutExtension(path.Replace('\\', '/')));

    private static IEnumerable<string> Dependencies(string project, string referenceKind) =>
        XDocument.Load(Path.Combine(RepositoryPaths.Root, "src", project, project + ".csproj"))
            .Descendants(referenceKind)
            .Select(reference => (string)reference.Attribute("Include")!);
}
