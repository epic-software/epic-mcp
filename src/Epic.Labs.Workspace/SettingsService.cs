using Settings = Epic.Domain.Settings;

namespace Epic.Labs.Workspace;

/// <summary>
/// Coordinates settings edits without provider or MCP dependencies.
/// </summary>
internal sealed class SettingsService(ISettingsStore store)
{
    /// <summary>Reads installation preferences independently of the selected workspace.</summary>
    internal Settings Read(CancellationToken cancellationToken) => store.Read(cancellationToken);

    /// <summary>Admits the complete edit before asking the store to commit it.</summary>
    internal Settings Save(string? organizationUrl, string commentWritingStyle, CancellationToken cancellationToken)
    {
        try
        {
            Uri? organization = null;
            if (!string.IsNullOrWhiteSpace(organizationUrl) && !Uri.TryCreate(organizationUrl.Trim(), UriKind.Absolute, out organization))
                throw new ArgumentException("Use an absolute HTTPS organization URL.", nameof(organizationUrl));
            var settings = store.Read(cancellationToken);
            settings.ConfigureAzureDevOps(organization, commentWritingStyle);
            store.Save(settings, cancellationToken);
            return settings;
        }
        catch (ArgumentException error) { throw new SettingsEditException(error.Message, error); }
    }
}

/// <summary>
/// Keeps the settings use case independent of the persistence provider.
/// </summary>
internal interface ISettingsStore
{
    /// <summary>Loads the persisted installation preferences.</summary>
    Settings Read(CancellationToken cancellationToken);
    /// <summary>Commits one validated settings edit.</summary>
    void Save(Settings settings, CancellationToken cancellationToken);
}

/// <summary>Lets the transport present rejected edits without exposing provider failures.</summary>
internal sealed class SettingsEditException(string message, Exception innerException) : Exception(message, innerException);
