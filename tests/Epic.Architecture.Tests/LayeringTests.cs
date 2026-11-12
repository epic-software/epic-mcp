using System.Reflection;
using Epic.Reviews.Data.Sql;
using Epic.Workspace.Data.Sql;
using Epic.Reviews.Contracts.Git;
using Epic.Reviews.Contracts.PullRequests;
using System.Xml.Linq;
using Xunit;

namespace Epic.Architecture.Tests;

[Trait("Requirement", "module-layering")]
public sealed class LayeringTests
{
    [Theory]
    [InlineData("Epic.Index")]
    [InlineData("Epic.Reviews")]
    [InlineData("Epic.Workspace")]
    public void FeatureAssemblies_DoNotOwnStorageReadinessContracts(string assemblyName)
    {
        Assert.DoesNotContain(Assembly.Load(assemblyName).GetTypes(),
            type => type.IsInterface && type.Name.Contains("Readiness", StringComparison.Ordinal));
    }

    [Fact]
    public void FeatureUseCases_DoNotDependOnAnApplicationProject()
    {
        var source = Path.Combine(ServerProcess.Repository, "src");
        Assert.False(File.Exists(Path.Combine(source, "Epic.Application", "Epic.Application.csproj")));
        foreach (var project in Directory.EnumerateFiles(source, "*.csproj", SearchOption.AllDirectories))
        {
            var references = XDocument.Load(project).Descendants("ProjectReference");
            Assert.DoesNotContain(references, reference => ((string?)reference.Attribute("Include"))?.Contains("Epic.Application", StringComparison.Ordinal) == true);
        }
        Assert.True(File.Exists(Path.Combine(source, "Epic.Reviews", "Finding.cs")));
        Assert.True(File.Exists(Path.Combine(source, "Epic.DomainDrivenDesign.Domain", "DefinitionService.cs")));
    }

    [Fact]
    public void ProductionProjects_DoNotReferenceTheRetiredSharedDomain()
    {
        var source = Path.Combine(ServerProcess.Repository, "src");
        Assert.False(File.Exists(Path.Combine(source, "Epic.Domain", "Epic.Domain.csproj")));
        foreach (var project in Directory.EnumerateFiles(source, "*.csproj", SearchOption.AllDirectories))
            Assert.DoesNotContain(XDocument.Load(project).Descendants("ProjectReference"),
                reference => ((string?)reference.Attribute("Include"))?.Contains("Epic.Domain/", StringComparison.Ordinal) == true);
    }

    [Theory, Trait("Requirement", "provider-service-contracts")]
    [InlineData("Epic.Contracts")]
    [InlineData("Epic.Ports")]
    public void ProductionProjects_DoNotReferenceRetiredProviderBoundaries(string retired)
    {
        var source = Path.Combine(ServerProcess.Repository, "src");
        Assert.False(File.Exists(Path.Combine(source, retired, retired + ".csproj")));
        foreach (var project in Directory.EnumerateFiles(source, "*.csproj", SearchOption.AllDirectories))
            Assert.DoesNotContain(XDocument.Load(project).Descendants("ProjectReference"),
                reference => ((string?)reference.Attribute("Include"))?.Contains(retired + "/", StringComparison.Ordinal) == true);
    }

    [Fact]
    public void CatalogConsumers_DoNotReadWorkspaceTablesOrDomainModels()
    {
        foreach (var module in new[] { "Epic.Reviews", "Epic.Index", "Epic.Reviews.Data.Sql", "Epic.Index.Data.Sql" })
        {
            var source = Path.Combine(ServerProcess.Repository, "src", module);
            foreach (var file in Directory.EnumerateFiles(source, "*.cs", SearchOption.AllDirectories)
                .Where(file => !file.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar, StringComparison.Ordinal)
                    && !file.Contains(Path.DirectorySeparatorChar + "bin" + Path.DirectorySeparatorChar, StringComparison.Ordinal)))
            {
                var code = File.ReadAllText(file);
                foreach (var dependency in new[] { "Epic.Workspace.Domain", "WorkspaceRepositoryRow", "WorkspaceRow", "RepositoryRemoteRow", "FROM Workspaces", "JOIN Workspaces", "RepositoryCatalog.ListAsync" })
                    Assert.DoesNotMatch(@"\b" + System.Text.RegularExpressions.Regex.Escape(dependency) + @"\b", code);
            }
        }
    }

    [Fact]
    public void Workspace_DoesNotDependOnIndexForReportGeneration()
    {
        var module = Path.Combine(ServerProcess.Repository, "src", "Epic.Workspace");
        foreach (var file in Directory.EnumerateFiles(module, "*.cs", SearchOption.AllDirectories)
            .Where(file => !file.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar, StringComparison.Ordinal)
                && !file.Contains(Path.DirectorySeparatorChar + "bin" + Path.DirectorySeparatorChar, StringComparison.Ordinal)))
        {
            var source = File.ReadAllText(file);
            Assert.DoesNotContain("Epic.Index", source, StringComparison.Ordinal);
            Assert.DoesNotContain("Epic.Modules.Index", source, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void Workspace_DoesNotOwnPullRequestBrowsingOrReviewStorage()
    {
        var module = Path.Combine(ServerProcess.Repository, "src", "Epic.Workspace");
        foreach (var file in Directory.EnumerateFiles(module, "*.cs", SearchOption.AllDirectories)
            .Where(file => !file.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar, StringComparison.Ordinal)
                && !file.Contains(Path.DirectorySeparatorChar + "bin" + Path.DirectorySeparatorChar, StringComparison.Ordinal)))
        {
            var source = File.ReadAllText(file).Replace("Epic.Reviews.Contracts", "", StringComparison.Ordinal);
            foreach (var dependency in new[] { "Epic.Reviews", "PullRequestObservationWriter", "WorkspacePullRequestReviewRow", "IPullRequestReviewStorageService", "RepositoryPullRequests", "IRepositoryBrowseStore", "IPullRequestQueryService", "IGitOriginQueryService" })
                Assert.DoesNotContain(dependency, source, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void WorkspaceDefinitionsAndSetup_KeepProviderAndProtocolCodeInAdapters()
    {
        var module = Path.Combine(ServerProcess.Repository, "src", "Epic.Workspace");
        var files = Directory.EnumerateFiles(Path.Combine(ServerProcess.Repository, "src", "Epic.DomainDrivenDesign.Domain"), "*.cs", SearchOption.AllDirectories)
            .Append(Path.Combine(module, "WorkspaceRegistration.cs"))
            .Append(Path.Combine(ServerProcess.Repository, "src", "Epic.Reviews", "RepositoryPullRequests.cs"))
            .Append(Path.Combine(module, "WorkItemReports.cs"));
        foreach (var file in files)
        {
            var source = File.ReadAllText(file);
            foreach (var dependency in new[]
            {
                "Epic.Connectors.Ado", "Epic.Connectors.GitHub", "Epic.Infra.Sql", "Microsoft.TeamFoundation", "Microsoft.VisualStudio.Services",
                "Microsoft.EntityFrameworkCore", "Microsoft.Data.Sqlite", "ModelContextProtocol", "Directory.", "File.",
                "AzureDevOps", "Azure DevOps"
            })
                Assert.DoesNotContain(dependency, source, StringComparison.Ordinal);
        }
    }

    [Theory, Trait("Requirement", "project-boundaries")]
    [InlineData("Epic.Workspace")]
    [InlineData("Epic.Reviews")]
    [InlineData("Epic.Index")]
    public void FeatureProjects_DoNotDependOnAdaptersOrModuleComposition(string project)
    {
        foreach (var dependency in ProjectDependencies(project))
            Assert.True(dependency.EndsWith(".Contracts", StringComparison.Ordinal)
                || dependency.EndsWith(".Domain", StringComparison.Ordinal)
                || dependency == "Epic.Mcp",
                $"{project} depends on implementation {dependency} instead of a port.");
    }

    [Fact, Trait("Requirement", "project-boundaries")]
    public void SharedContracts_DoNotPullInDomainModelsAdaptersOrProtocols()
    {
        foreach (var project in Directory.EnumerateDirectories(Path.Combine(ServerProcess.Repository, "src"), "Epic.*.Contracts")
            .Where(directory => File.Exists(Path.Combine(directory, Path.GetFileName(directory) + ".csproj"))))
        {
            var name = Path.GetFileName(project);
            Assert.All(ProjectDependencies(name), dependency => Assert.EndsWith(".Contracts", dependency, StringComparison.Ordinal));
            Assert.Empty(XDocument.Load(Path.Combine(project, name + ".csproj")).Descendants("PackageReference"));
        }
    }

    [Fact, Trait("Requirement", "project-boundaries")]
    public void Host_DoesNotTakeSourceDependenciesOnOptionalModuleImplementations()
    {
        Assert.All(ProjectDependencies("Epic.Mcp.Host"), dependency =>
            Assert.True(dependency.EndsWith(".Contracts", StringComparison.Ordinal) || dependency is "Epic.Mcp" or "Epic.Configuration",
                $"The host references implementation {dependency}, which defeats independent module loading."));
    }

    [Fact, Trait("Requirement", "project-boundaries")]
    public void Adapters_DoNotDependOnTheHostModuleEntrypointsOrDeployment()
    {
        var projects = Directory.EnumerateDirectories(Path.Combine(ServerProcess.Repository, "src"), "Epic.*")
            .Where(directory => File.Exists(Path.Combine(directory, Path.GetFileName(directory) + ".csproj")))
            .Select(Path.GetFileName).Where(name => name is not null &&
                (name.Contains(".Data.", StringComparison.Ordinal) || name.StartsWith("Epic.Infra.", StringComparison.Ordinal)
                    || name.StartsWith("Epic.Connectors.", StringComparison.Ordinal)));
        foreach (var project in projects)
            Assert.DoesNotContain(ProjectDependencies(project!), dependency =>
                dependency.StartsWith("Epic.Modules.", StringComparison.Ordinal)
                || dependency is "Epic.Mcp.Host" or "Epic.Database.Migrations");
    }

    private static IEnumerable<string> ProjectDependencies(string project) =>
        XDocument.Load(Path.Combine(ServerProcess.Repository, "src", project, project + ".csproj"))
            .Descendants("ProjectReference").Select(reference =>
                Path.GetFileNameWithoutExtension((string)reference.Attribute("Include")!));
}
