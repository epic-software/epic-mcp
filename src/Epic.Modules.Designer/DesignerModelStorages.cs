using Epic.Designer.Contracts;
using Epic.Mcp;
using Epic.Modules.Designer.Reading;
using Epic.Requests;
using Epic.Workspace.Contracts;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol.Protocol;

namespace Epic.Modules.Designer;

/// <summary>
/// Gives the tools that list workspaces, contexts and scenarios and read a flow the models of the storage that their
/// call names.
/// </summary>
/// <remarks>
/// <para>
/// The local storage is the database of this PC. The connected storage is the host the PC is connected to, whose
/// models are read and never changed from here. A call that names no storage reads this PC, where every change of a
/// model is made.
/// </para>
/// <para>
/// On a connected PC every result names the storage that answered. On a PC on its own there is nothing to choose, so
/// the tools list no storage argument and their results have no such member.
/// </para>
/// <para>Immutable after construction and safe for concurrent calls.</para>
/// </remarks>
/// <param name="local">The models in the database of this PC.</param>
/// <param name="connected">The models of the host, or <see langword="null"/> when no host is configured.</param>
/// <param name="named">Whether results name their storage, which they do on a connected PC.</param>
/// <param name="host">Holds the requests of one call to one sign-in, or <see langword="null"/> when no host is configured.</param>
internal sealed class DesignerModelStorages(DesignerModelReads local, DesignerModelReads? connected, bool named,
    IDesignerHostOperation? host = null)
{
    /// <summary>
    /// What a model reads for the storage argument.
    /// </summary>
    internal const string ArgumentDescription =
        "Where the models are kept: local for the database on this PC, connected for the host this installation is connected to. " +
        "The two hold separate models with IDs of the same form. Omit it to read this PC, where every change of a model is made. " +
        "Pass connected only to read the host's models, which this PC does not change. The IDs in the call must come from the same storage.";

    /// <summary>
    /// Composes the selection from the services of the installation: the local services without a key, and the
    /// services of the host under the key <see cref="DesignerStorage.Connected"/> when they are registered.
    /// </summary>
    /// <param name="services">The services of the installation.</param>
    /// <param name="kind">The kind of installation.</param>
    /// <returns>The selection.</returns>
    internal static DesignerModelStorages Compose(IServiceProvider services, InstallationKind kind)
    {
        ArgumentNullException.ThrowIfNull(services);
        DesignerModelReads? connected = services.GetKeyedService<IDesignerDefinitions>(DesignerStorage.Connected) is null
            ? null
            : new(services, DesignerStorage.Connected);
        return new(new(services, key: null), connected, kind == InstallationKind.Connected, services.GetService<IDesignerHostOperation>());
    }

    /// <summary>
    /// Runs one read on the storage that its call names, inside the envelope that every Designer tool shares.
    /// </summary>
    /// <typeparam name="T">The type of the result.</typeparam>
    /// <param name="authorization">The permissions of the caller.</param>
    /// <param name="storage">The storage that the call names, or <see langword="null"/> for this PC.</param>
    /// <param name="read">The read on the models of the storage.</param>
    /// <returns>The result with its storage on a connected PC, or an error result.</returns>
    internal Task<CallToolResult> RunAsync<T>(ICapabilityAuthorization authorization, DesignerStorage? storage,
        Func<DesignerModelReads, Task<T>> read) =>
        DesignerToolPolicy.RunResultAsync(authorization, [WorkspaceActions.Read, DesignerActions.Read], async () =>
        {
            DesignerStorage chosen = storage ?? DesignerStorage.Local;
            DesignerModelReads models = chosen == DesignerStorage.Local
                ? local
                : connected ?? throw new DesignerValidationException(DesignerStorages.NotConnected);
            using IDisposable? scope = chosen == DesignerStorage.Connected ? host?.Begin() : null;
            T value = await read(models).ConfigureAwait(false);
            return named ? DesignerStorageNamedResult.Ok(value, chosen) : ToolResults.Ok(value);
        });
}

/// <summary>
/// The reads of the models in one storage that the older read tools call. Each is resolved when a tool needs it, so a
/// tool that lists contexts needs nothing of the processes.
/// </summary>
/// <param name="services">The services of the installation.</param>
/// <param name="key">The key of the storage, or <see langword="null"/> for the database of this PC.</param>
internal sealed class DesignerModelReads(IServiceProvider services, DesignerStorage? key)
{
    /// <summary>
    /// Gets the context definitions.
    /// </summary>
    internal IDesignerDefinitions Definitions => Get<IDesignerDefinitions>();

    /// <summary>
    /// Gets the scenarios and flows.
    /// </summary>
    internal IDesignerProcesses Processes => Get<IDesignerProcesses>();

    /// <summary>
    /// Gets the workspaces that Designer can use in the storage. Those of this PC are the ones its catalogue lists for Designer.
    /// </summary>
    internal IDesignerWorkspaces Workspaces => key is null
        ? new CatalogWorkspaces(services.GetRequiredService<IWorkspaceCatalogQueryService>())
        : Get<IDesignerWorkspaces>();

    private T Get<T>() where T : notnull => key is { } storage ? services.GetRequiredKeyedService<T>(storage) : services.GetRequiredService<T>();

    private sealed class CatalogWorkspaces(IWorkspaceCatalogQueryService catalog) : IDesignerWorkspaces
    {
        /// <inheritdoc />
        public Task<DesignerWorkspaceCatalog> ListWorkspacesAsync(CancellationToken cancellationToken) =>
            Task.FromResult(new DesignerWorkspaceCatalog([.. catalog.ListWorkspaces(WorkspaceCatalogScope.OrganizationId, cancellationToken)
                .Select(workspace => new DesignerWorkspaceEntry(workspace.Id, workspace.Code, workspace.Name))]));
    }
}
