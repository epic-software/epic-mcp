using System.Reflection;
using System.Text.Json;
using Epic.Mcp;
using Epic.Modules.Workspace;
using Epic.Workspace;
using Epic.Workspace.Contracts;
using Epic.Workspace.Contracts.WorkItems;
using ModelContextProtocol.Server;

namespace Epic.Architecture.Tests;

/// <summary>
/// Checks Workspace module composition and ownership through reflection and registration fixtures.
/// </summary>
[Property("Requirement", "workspace-module")]
public sealed class WorkspaceModuleTests
{
    private static Assembly Sut => typeof(WorkspaceRegistration).Assembly;

    /// <summary>
    /// Keeps the reporting workflow usable without the optional Reviews boundary.
    /// </summary>
    [Test]
    [Property("Requirement", "workspace-reporting-contracts")]
    public async Task ReportingContracts_BelongToWorkspaceWithoutReviewsDependencies()
    {
        // Arrange
        Assembly contracts = typeof(WorkspaceCatalogScope).Assembly;

        // Act
        var actual = contracts.GetName().Name;

        // Assert
        await Assert.That(actual).IsEqualTo("Epic.Workspace.Contracts");
        await Assert.That(typeof(IWorkItemReportService).Assembly).IsSameReferenceAs(contracts);
        await Assert.That(typeof(WorkItemReportDto).Assembly).IsSameReferenceAs(contracts);
        await Assert.That(typeof(WorkItemReportAccessException).Assembly).IsSameReferenceAs(contracts);
        await Assert.That(contracts.GetReferencedAssemblies()).DoesNotContain(reference =>
            reference.Name != "Epic.Primitives" && reference.Name?.StartsWith("System.", StringComparison.Ordinal) != true);
        await Assert.That(typeof(WorkItemReports).Assembly.GetReferencedAssemblies()).DoesNotContain(reference =>
            reference.Name!.StartsWith("Epic.Reviews", StringComparison.Ordinal));
    }

    [Test]
    public async Task SqlAdapter_KeepsStorageTypesPrivate()
    {
        // Arrange
        Assembly adapter = typeof(Epic.Workspace.Data.Sql.WorkspaceDataModel).Assembly;

        // Act
        Type[] actual = adapter.GetExportedTypes();

        // Assert
        await Assert.That(actual).DoesNotContain(type => type.Name.EndsWith("Row", StringComparison.Ordinal)
            || type.Name is "WorkspaceDbContext" or "SqliteDefinitionStorageService" or "SqliteWorkspaceRegistrationStorageService");
    }

    [Test]
    public async Task EntryPoint_OwnsTheModuleWithoutAnInnerModuleInTheFeatureLibrary()
    {
        // Arrange
        Assembly module = typeof(WorkspaceModule).Assembly;

        // Act
        var actual = module.GetName().Name;

        // Assert
        await Assert.That(actual).IsEqualTo("Epic.Modules.Workspace");
        await Assert.That(module.GetTypes().Where(type => typeof(IMcpModule).IsAssignableFrom(type)).Single()).IsEqualTo(typeof(WorkspaceModule));

        Assembly feature = Sut;
        await Assert.That(feature.GetTypes()).DoesNotContain(type => typeof(IMcpModule).IsAssignableFrom(type));
        await Assert.That(feature.GetReferencedAssemblies()).DoesNotContain(reference => reference.Name is
            "Epic.Modules.Workspace" or "Epic.Workspace.Data.Sql" or "Epic.Infra.Sqlite" or "Epic.Mcp");

    }

    [Test]
    public async Task FeatureLibrary_CanBeConsumedWithoutModuleTransportOrFrontendDependencies()
    {
        // Arrange
        Assembly feature = Sut;

        // Act
        var actual = feature.GetManifestResourceNames();

        // Assert
        await Assert.That(actual).IsEmpty();

    }

}
