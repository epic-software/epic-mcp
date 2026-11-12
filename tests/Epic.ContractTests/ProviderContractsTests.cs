using Epic.Configuration;
using Epic.Providers.Contracts.Git;
using Epic.Providers.Contracts.PullRequests;
using Epic.Providers.Contracts.Repositories;
using Epic.Providers.Contracts.WorkItems;
using Xunit;

namespace Epic.ContractTests;

[Trait("Requirement", "provider-service-contracts")]
public sealed class ProviderContractsTests
{
    [Fact]
    public void ProviderBoundary_SharesServicesAndDtosWithoutOwningInstallationConfiguration()
    {
        var assembly = typeof(IPullRequestQueryService).Assembly;
        Assert.Equal("Epic.Providers.Contracts", assembly.GetName().Name);
        foreach (var type in new[]
        {
            typeof(IWorkItemReportService), typeof(IPullRequestProviderQueryService), typeof(IGitOriginQueryService),
            typeof(WorkItemReportDto), typeof(ProviderRepositoryDto), typeof(PullRequestLocatorDto),
            typeof(PullRequestSnapshotDto), typeof(PullRequestPreviewDto), typeof(PullRequestEvidenceDto),
            typeof(PullRequestCommitDto), typeof(PullRequestChangeDto), typeof(PullRequestReviewerDto), typeof(PullRequestPolicyDto)
        }) Assert.Same(assembly, type.Assembly);
        Assert.NotSame(assembly, typeof(InstallationDefaults).Assembly);
        foreach (var type in assembly.GetExportedTypes())
        {
            Assert.StartsWith("Epic.Providers.Contracts.", type.Namespace!, StringComparison.Ordinal);
            if (type.IsInterface) Assert.EndsWith("Service", type.Name, StringComparison.Ordinal);
            else if (!typeof(Exception).IsAssignableFrom(type)) Assert.EndsWith("Dto", type.Name, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void ProviderBoundary_HasOnlyFrameworkDependencies()
    {
        Assert.All(typeof(IPullRequestQueryService).Assembly.GetReferencedAssemblies(), reference =>
            Assert.StartsWith("System.", reference.Name!, StringComparison.Ordinal));
    }
}
