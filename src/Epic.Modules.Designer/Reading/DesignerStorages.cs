using Epic.Designer.Contracts;
using Epic.Modules.Designer.Requests;
using Microsoft.Extensions.DependencyInjection;

namespace Epic.Modules.Designer.Reading;

/// <summary>
/// Gives the read tools the reads of the storage that their call names.
/// </summary>
/// <remarks>
/// <para>
/// The local storage is the database of the installation, and every installation has it. The connected storage is the
/// host that a PC is connected to, and only a connected PC has it. A read that names no storage reads the local
/// storage, on every installation: <c>designer_change</c> writes there only, and the addresses and versions of both
/// storages have the same form, so a read of the host by default would hand a model an ID and a version that a change
/// then applies to another thing of this PC. A read reaches the host only when it names the connected storage.
/// </para>
/// <para>
/// The host serves no provider ports, so its reads have no requirement trace: a requirement reads from the shared
/// requirements, as on an installation without the provider ports. The contracts of <c>designer_change</c> are the
/// same for both storages, because that tool writes on this PC.
/// </para>
/// <para>
/// Immutable after construction and safe for concurrent calls.
/// </para>
/// </remarks>
internal sealed class DesignerStorages
{
    /// <summary>
    /// What a call for the connected storage is told on an installation that is not connected to a host.
    /// </summary>
    internal const string NotConnected =
        "This installation is not connected to a host, so it has no connected Designer models. Omit storage or pass local.";

    /// <summary>
    /// What a model reads for the storage argument of a read tool.
    /// </summary>
    internal const string ArgumentDescription =
        "Where the models are kept: local for the database on this PC, connected for the host this installation is connected to. " +
        "The two hold separate models with addresses of the same form. Omit it to read this PC, which designer_change changes. " +
        "Pass connected only to read the host's models, which designer_change does not change.";

    private readonly DesignerReads _local;
    private readonly DesignerReads? _connected;
    private readonly IDesignerHostOperation? _host;

    /// <summary>
    /// Creates the selection over the storages of one installation.
    /// </summary>
    /// <param name="local">The reads over the database of the installation.</param>
    /// <param name="connected">The reads over the host, or <see langword="null"/> when no host is configured.</param>
    /// <param name="host">Holds the requests of one read to one sign-in, or <see langword="null"/> when no host is configured.</param>
    internal DesignerStorages(DesignerReads local, DesignerReads? connected, IDesignerHostOperation? host = null)
    {
        ArgumentNullException.ThrowIfNull(local);
        _local = local;
        _connected = connected;
        _host = host;
    }

    /// <summary>
    /// Composes the selection from the services of the installation: the local services without a key, and the
    /// services of the host under the key <see cref="DesignerStorage.Connected"/> when they are registered.
    /// </summary>
    /// <param name="services">The services of the installation.</param>
    /// <returns>The selection.</returns>
    internal static DesignerStorages Compose(IServiceProvider services)
    {
        ArgumentNullException.ThrowIfNull(services);
        DesignerChangeContracts contracts = services.GetRequiredService<DesignerChangeContracts>();
        var local = new DesignerReads(services.GetRequiredService<IDesignerDefinitions>(), services.GetRequiredService<IDesignerProcesses>(),
            services.GetRequiredService<IDesignerRequirements>(), services.GetService<IDesignerTraces>(), contracts,
            services.GetService<IDesignerSourceRecords>(), services.GetService<IDesignerEvidenceRecords>());
        DesignerReads? connected = services.GetKeyedService<IDesignerDefinitions>(DesignerStorage.Connected) is { } definitions
            ? new(definitions, services.GetRequiredKeyedService<IDesignerProcesses>(DesignerStorage.Connected),
                services.GetRequiredKeyedService<IDesignerRequirements>(DesignerStorage.Connected), traces: null, contracts,
                services.GetKeyedService<IDesignerSourceRecords>(DesignerStorage.Connected),
                services.GetKeyedService<IDesignerEvidenceRecords>(DesignerStorage.Connected))
            : null;
        return new(local, connected, services.GetService<IDesignerHostOperation>());
    }

    /// <summary>
    /// Names the storage that a read reaches.
    /// </summary>
    /// <param name="storage">The storage that the call names, or <see langword="null"/> for the local one.</param>
    /// <returns>The named storage, or the local storage when the call names none.</returns>
    /// <exception cref="DesignerValidationException">The call names a storage that this installation does not have.</exception>
    internal DesignerStorage OfRead(DesignerStorage? storage) => storage switch
    {
        null => DesignerStorage.Local,
        DesignerStorage.Connected when _connected is null => throw new DesignerValidationException(NotConnected),
        { } named => named
    };

    /// <summary>
    /// Starts one read. A read of the host can take several requests, which go out as one sign-in.
    /// </summary>
    /// <param name="storage">The storage that <see cref="OfRead"/> named.</param>
    /// <returns>What ends the read, or <see langword="null"/> when there is nothing to hold.</returns>
    internal IDisposable? Begin(DesignerStorage storage) => storage == DesignerStorage.Connected ? _host?.Begin() : null;

    /// <summary>
    /// Gets the reads of a storage that <see cref="OfRead"/> named.
    /// </summary>
    /// <param name="storage">The storage.</param>
    /// <returns>The reads over that storage.</returns>
    /// <exception cref="DesignerValidationException">This installation does not have the storage.</exception>
    internal DesignerReads For(DesignerStorage storage) => storage == DesignerStorage.Connected
        ? _connected ?? throw new DesignerValidationException(NotConnected)
        : _local;
}
