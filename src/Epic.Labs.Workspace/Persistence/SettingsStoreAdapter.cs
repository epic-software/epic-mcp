namespace Epic.Labs.Workspace.Persistence;
using Epic.Domain;

/// <summary>
/// Binds the module's settings port to the shared EF database.
/// </summary>
internal sealed class SettingsStoreAdapter(Epic.Infra.Sql.SettingsStore store) : ISettingsStore
{
    /// <inheritdoc/>
    public Settings Read(CancellationToken cancellationToken) => store.Read(cancellationToken);
    /// <inheritdoc/>
    public void Save(Settings settings, CancellationToken cancellationToken) => store.Save(settings, cancellationToken);
}
