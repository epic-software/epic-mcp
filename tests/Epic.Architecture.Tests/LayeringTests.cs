using Epic.Providers.Contracts.Git;
using Epic.Providers.Contracts.PullRequests;
using System.Xml.Linq;
using Xunit;

namespace Epic.Architecture.Tests;

[Trait("Requirement", "module-layering")]
public sealed class LayeringTests
{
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
        Assert.True(File.Exists(Path.Combine(source, "Epic.Labs.Reviews", "Finding.cs")));
        Assert.True(File.Exists(Path.Combine(source, "Epic.Labs.Workspace", "Definitions", "DefinitionService.cs")));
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
        foreach (var module in new[] { "Epic.Labs.Reviews", "Epic.Labs.Index" })
        {
            var source = Path.Combine(ServerProcess.Repository, "src", module);
            foreach (var file in Directory.EnumerateFiles(source, "*.cs", SearchOption.AllDirectories)
                .Where(file => !file.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar, StringComparison.Ordinal)
                    && !file.Contains(Path.DirectorySeparatorChar + "bin" + Path.DirectorySeparatorChar, StringComparison.Ordinal)))
            {
                var code = File.ReadAllText(file);
                foreach (var dependency in new[] { "Epic.Labs.Workspace.Domain", "WorkspaceRepositoryRow", "WorkspaceRow", "RepositoryRemoteRow", "FROM Workspaces", "JOIN Workspaces", "RepositoryCatalog.ListAsync" })
                    Assert.DoesNotContain(dependency, code, StringComparison.Ordinal);
            }
        }
    }

    [Fact]
    public void Workspace_UsesIndexContractsWithoutReferencingIndexImplementation()
    {
        var module = Path.Combine(ServerProcess.Repository, "src", "Epic.Labs.Workspace");
        foreach (var file in Directory.EnumerateFiles(module, "*.cs", SearchOption.AllDirectories)
            .Where(file => !file.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar, StringComparison.Ordinal)
                && !file.Contains(Path.DirectorySeparatorChar + "bin" + Path.DirectorySeparatorChar, StringComparison.Ordinal)))
        {
            var source = File.ReadAllText(file).Replace("Epic.Labs.Index.Contracts", "", StringComparison.Ordinal);
            Assert.DoesNotContain("Epic.Labs.Index", source, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void Workspace_DoesNotOwnPullRequestBrowsingOrReviewStorage()
    {
        var module = Path.Combine(ServerProcess.Repository, "src", "Epic.Labs.Workspace");
        foreach (var file in Directory.EnumerateFiles(module, "*.cs", SearchOption.AllDirectories)
            .Where(file => !file.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar, StringComparison.Ordinal)
                && !file.Contains(Path.DirectorySeparatorChar + "bin" + Path.DirectorySeparatorChar, StringComparison.Ordinal)))
        {
            var source = File.ReadAllText(file).Replace("Epic.Labs.Reviews.Contracts", "", StringComparison.Ordinal);
            foreach (var dependency in new[] { "Epic.Labs.Reviews", "PullRequestObservations", "WorkspacePullRequestReviewRow", "IRepositoryReviewStore", "RepositoryPullRequests", "IRepositoryBrowseStore", "IPullRequestQueryService", "IGitOriginQueryService" })
                Assert.DoesNotContain(dependency, source, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void WorkspaceDefinitionsAndSetup_KeepProviderAndProtocolCodeInAdapters()
    {
        var module = Path.Combine(ServerProcess.Repository, "src", "Epic.Labs.Workspace");
        var files = Directory.EnumerateFiles(Path.Combine(module, "Definitions"), "*.cs", SearchOption.AllDirectories)
            .Append(Path.Combine(module, "WorkspaceRegistration.cs"))
            .Append(Path.Combine(ServerProcess.Repository, "src", "Epic.Labs.Reviews", "RepositoryPullRequests.cs"))
            .Append(Path.Combine(module, "WorkItemReports.cs"));
        foreach (var file in files)
        {
            var source = File.ReadAllText(file);
            foreach (var dependency in new[]
            {
                "Epic.Ado.Connector", "Epic.Infra.Sql", "Microsoft.TeamFoundation", "Microsoft.VisualStudio.Services",
                "Microsoft.EntityFrameworkCore", "Microsoft.Data.Sqlite", "ModelContextProtocol", "Directory.", "File.",
                "AzureDevOps", "Azure DevOps"
            })
                Assert.DoesNotContain(dependency, source, StringComparison.Ordinal);
        }
    }
}
