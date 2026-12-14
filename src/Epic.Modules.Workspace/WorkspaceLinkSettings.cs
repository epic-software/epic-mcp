using System.Text.Json;
using Epic.Configuration;
using Epic.Workspace.Contracts;

namespace Epic.Modules.Workspace;

/// <summary>
/// Keeps the installation's linking preference with its settings owner.
/// </summary>
internal sealed class WorkspaceLinkSettings(IConfigurationStorage storage) : IConfigurationOwner
{
    /// <summary>
    /// Separates workspace preferences from connector configuration.
    /// </summary>
    internal const string OwnerId = "workspace.context";

    /// <inheritdoc/>
    public ConfigurationSpec DescribePage() => new(OwnerId, "Workspace linking", WorkspaceActions.Read, WorkspaceActions.Write, [
        new("askBeforeLinking", "Ask before linking a workspace to a chat or project", "toggle")
    ]);

    /// <summary>
    /// Makes automatic linking the default until the user saves a different preference.
    /// </summary>
    internal async ValueTask<bool> AskBeforeLinkingAsync(CancellationToken cancellationToken)
    {
        JsonElement? values = await storage.GetValuesAsync(OwnerId, cancellationToken);
        return values is not null && Read(values.Value);
    }

    /// <inheritdoc/>
    public async ValueTask<JsonElement> GetValuesAsync(CancellationToken cancellationToken) =>
        Project(await AskBeforeLinkingAsync(cancellationToken));

    /// <inheritdoc/>
    public async ValueTask<JsonElement> SaveValuesAsync(JsonElement values, CancellationToken cancellationToken)
    {
        JsonElement document = Project(Read(values));
        await storage.SaveValuesAsync(OwnerId, document, cancellationToken);
        return document;
    }

    private static bool Read(JsonElement values)
    {
        if (values.ValueKind != JsonValueKind.Object
            || !values.TryGetProperty("askBeforeLinking", out JsonElement value)
            || value.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
        {
            throw new ConfigurationRequestException("Provide askBeforeLinking as a boolean.");
        }
        return value.GetBoolean();
    }

    private static JsonElement Project(bool askBeforeLinking) => JsonSerializer.SerializeToElement(new { askBeforeLinking });
}
