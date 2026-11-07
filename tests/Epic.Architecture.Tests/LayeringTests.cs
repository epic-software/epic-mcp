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
        Assert.True(File.Exists(Path.Combine(source, "Epic.Labs.Findings", "Finding.cs")));
        Assert.True(File.Exists(Path.Combine(source, "Epic.Labs.Workspace", "Definitions", "DefinitionService.cs")));
    }

    [Fact]
    public void WorkspaceDefinitionsAndSetup_KeepProviderAndProtocolCodeInAdapters()
    {
        var module = Path.Combine(ServerProcess.Repository, "src", "Epic.Labs.Workspace");
        var files = Directory.EnumerateFiles(Path.Combine(module, "Definitions"), "*.cs", SearchOption.AllDirectories)
            .Append(Path.Combine(module, "WorkspaceRegistration.cs"))
            .Append(Path.Combine(module, "RepositoryPullRequests.cs"))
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
