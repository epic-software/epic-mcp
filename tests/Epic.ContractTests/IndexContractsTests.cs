using Epic.Providers.Contracts.Repositories;
using Epic.Labs.Index.Contracts.Dossiers;
using Epic.Labs.Workspace;
using Xunit;

namespace Epic.ContractTests;

[Trait("Requirement", "index-contracts")]
public sealed class IndexContractsTests
{
    [Fact]
    public void PublishedIndexApi_OwnsTheDestinationAndFormatWithoutOwningTheWorkspaceSourceOperation()
    {
        var assembly = typeof(WorkItemDossierSchema).Assembly;
        Assert.Equal("Epic.Labs.Index.Contracts", assembly.GetName().Name);
        Assert.Same(assembly, typeof(WorkItemDossierHandoff).Assembly);
        foreach (var type in assembly.GetExportedTypes())
        {
            Assert.Equal("Epic.Labs.Index.Contracts.Dossiers", type.Namespace);
            Assert.DoesNotContain(typeof(ProviderRepositoryDto).Assembly.GetExportedTypes(), providerType => providerType.Name == type.Name);
        }
        Assert.Null(typeof(WorkItemDossierHandoff).GetField("OpenToolName"));
        Assert.Equal("open_work_item", WorkItemTools.ReadName);
    }

    [Fact]
    public void PublishedIndexApi_HasOnlyFrameworkDependencies()
    {
        Assert.All(typeof(WorkItemDossierSchema).Assembly.GetReferencedAssemblies(), reference =>
            Assert.StartsWith("System.", reference.Name!, StringComparison.Ordinal));
    }
}
