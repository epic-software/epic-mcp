using Epic.Workspace;
using Microsoft.EntityFrameworkCore;

namespace Epic.Workspace.Data.Sql;

/// <summary>
/// Publishes this owner mapping to deployment tooling without loading another module model.
/// </summary>
public static class WorkspaceDataModel
{
    /// <summary>
    /// Applies only this owner tables and relationships.
    /// </summary>
    /// <param name="model">The model builder used by Workspace or the deployment migration model.</param>
    /// <remarks>Configures mappings only. Does not open a database or apply migrations.</remarks>
    public static void Configure(ModelBuilder model)
    {
        model.ApplyConfiguration(new WorkspaceConfiguration());
        model.ApplyConfiguration(new WorkspaceContextConfiguration());
        model.ApplyConfiguration(new WorkspaceRepositoryConfiguration());
        model.ApplyConfiguration(new ProviderConnectionConfiguration());
        model.ApplyConfiguration(new RepositoryRemoteConfiguration());
        model.ApplyConfiguration(new RepositoryConfiguration());
    }
}
