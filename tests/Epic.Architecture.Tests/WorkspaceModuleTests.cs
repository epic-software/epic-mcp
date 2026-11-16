using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json;
using Epic.Mcp;
using Epic.Modules.Workspace;
using Epic.Workspace;
using Epic.Workspace.Contracts;
using Epic.Workspace.Contracts.WorkItems;
using ModelContextProtocol.Server;
using Xunit;

namespace Epic.Architecture.Tests;

[Trait("Requirement", "workspace-module")]
public sealed class WorkspaceModuleTests
{
    /// <summary>
    /// Keeps the reporting workflow usable without the optional Reviews boundary.
    /// </summary>
    [Fact]
    [Trait("Requirement", "workspace-reporting-contracts")]
    public void ReportingContracts_BelongToWorkspaceWithoutReviewsDependencies()
    {
        Assembly contracts = typeof(WorkspaceCatalogScope).Assembly;
        Assert.Equal("Epic.Workspace.Contracts", contracts.GetName().Name);
        Assert.Same(contracts, typeof(IWorkItemReportService).Assembly);
        Assert.Same(contracts, typeof(WorkItemReportDto).Assembly);
        Assert.Same(contracts, typeof(WorkItemReportAccessException).Assembly);
        Assert.All(contracts.GetReferencedAssemblies(), reference =>
            Assert.StartsWith("System.", reference.Name!, StringComparison.Ordinal));
        Assert.DoesNotContain(typeof(WorkItemReports).Assembly.GetReferencedAssemblies(), reference =>
            reference.Name!.StartsWith("Epic.Reviews", StringComparison.Ordinal));
    }

    [Fact]
    public void DomainAssembly_KeepsAggregateMutationInsideItsBoundary()
    {
        Assert.Empty(typeof(Epic.Workspace.Domain.Workspace).Assembly.GetCustomAttributes<InternalsVisibleToAttribute>());
    }

    [Fact]
    public void SqlAdapter_KeepsStorageTypesPrivateWithoutFriendAssemblies()
    {
        Assembly adapter = typeof(Epic.Workspace.Data.Sql.WorkspaceDataModel).Assembly;
        Assert.Empty(adapter.GetCustomAttributes<InternalsVisibleToAttribute>());
        Assert.DoesNotContain(adapter.GetExportedTypes(), type => type.Name.EndsWith("Row", StringComparison.Ordinal)
            || type.Name is "WorkspaceDbContext" or "SqliteDefinitionStorageService" or "SqliteWorkspaceRegistrationStorageService");
    }

    [Fact]
    public void EntryPoint_OwnsTheModuleWithoutAnInnerModuleInTheFeatureLibrary()
    {
        Assembly module = typeof(WorkspaceModule).Assembly;
        Assert.Equal("Epic.Modules.Workspace", module.GetName().Name);
        Assert.Equal(typeof(WorkspaceModule), Assert.Single(module.GetTypes(),
            type => typeof(IMcpModule).IsAssignableFrom(type)));

        Assembly feature = typeof(WorkspaceRegistration).Assembly;
        Assert.DoesNotContain(feature.GetTypes(), type => typeof(IMcpModule).IsAssignableFrom(type));
        Assert.DoesNotContain(feature.GetReferencedAssemblies(), reference => reference.Name is
            "Epic.Modules.Workspace" or "Epic.Workspace.Data.Sql" or "Epic.Infra.Sqlite" or "Epic.Mcp");

    }

    [Fact]
    public void FeatureLibrary_CanBeConsumedWithoutModuleTransportOrFrontendDependencies()
    {
        Assembly feature = typeof(WorkspaceRegistration).Assembly;
        Assert.Empty(feature.GetCustomAttributes<InternalsVisibleToAttribute>());
        Assert.Empty(feature.GetManifestResourceNames());

    }

}
