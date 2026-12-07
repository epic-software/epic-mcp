using System.Text.Json;

namespace Epic.Configuration;

/// <summary>
/// Contributes a settings page whose values belong to one workspace.
/// </summary>
/// <remarks>
/// The page shares discovery, the form and the page identity space with the pages of
/// <see cref="IConfigurationOwner"/>. Its values live wherever the owner keeps them: the shared settings
/// storage is not involved unless the owner uses it. The owner decides which workspaces it serves and
/// refuses the others.
/// </remarks>
public interface IWorkspaceConfigurationOwner
{
    /// <summary>Allows discovery before any settings access. The scope of the page is <see cref="ConfigurationScopes.Workspace"/>.</summary>
    ConfigurationSpec DescribePage();

    /// <summary>Returns the values of one workspace that the page allows a caller to see.</summary>
    /// <param name="workspaceId">The workspace whose values are read.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    ValueTask<JsonElement> GetValuesAsync(Guid workspaceId, CancellationToken cancellationToken);

    /// <summary>Delegates validation and saving of one workspace's values to the settings owner.</summary>
    /// <param name="workspaceId">The workspace whose values are saved.</param>
    /// <param name="values">The edited values as one JSON object.</param>
    /// <param name="cancellationToken">Cancels the save.</param>
    ValueTask<JsonElement> SaveValuesAsync(Guid workspaceId, JsonElement values, CancellationToken cancellationToken);
}
