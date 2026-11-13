using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json;
using Epic.Mcp;
using Epic.Modules.Workspace;
using Epic.Workspace;
using ModelContextProtocol.Server;
using Xunit;

namespace Epic.Architecture.Tests;

[Trait("Requirement", "workspace-module")]
public sealed class WorkspaceModuleTests
{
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
