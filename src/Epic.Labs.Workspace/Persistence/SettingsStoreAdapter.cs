namespace Epic.Labs.Workspace.Persistence;

/// <summary>
/// Binds the module's settings port to the shared EF database.
/// </summary>
internal sealed class SettingsStoreAdapter(Epic.Infra.Sql.SettingsStore store) : ISettingsStore
{
    /// <inheritdoc/>
    public Epic.Domain.Settings Read(CancellationToken cancellationToken) => store.Read(cancellationToken);
    /// <inheritdoc/>
    public void Save(Epic.Domain.Settings settings, CancellationToken cancellationToken) => store.Save(settings, cancellationToken);
}
