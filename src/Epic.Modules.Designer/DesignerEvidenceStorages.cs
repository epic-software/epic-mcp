using Epic.Designer.Contracts;
using Epic.Mcp;
using Epic.Modules.Designer.Reading;
using Epic.Requests;
using Epic.Workspace.Contracts;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol.Protocol;

namespace Epic.Modules.Designer;

/// <summary>
/// Gives the tools for Git sources, evidence, traces and work items the services of the storage that their call names.
/// </summary>
/// <remarks>
/// <para>
/// The local storage is the database of this PC. The connected storage is the host the PC is connected to: the PC still
/// reads the provider with its own credentials, and the host keeps the record. A call that names no storage works on
/// this PC, as every Designer read and change does.
/// </para>
/// <para>
/// On a connected PC every result names the storage that it came from or went to. On a PC on its own there is nothing
/// to choose, so its tools list no storage argument and their results have no such member, see <see cref="DesignerStorageTools"/>.
/// </para>
/// </remarks>
/// <param name="local">The services over the database of this PC.</param>
/// <param name="connected">The services over the host, or <see langword="null"/> when no host is configured.</param>
/// <param name="named">Whether results name their storage, which they do on a connected PC.</param>
/// <param name="host">Holds the requests of one call to one sign-in, or <see langword="null"/> when no host is configured.</param>
internal sealed class DesignerEvidenceStorages(DesignerEvidenceServices local, DesignerEvidenceServices? connected, bool named,
    IDesignerHostOperation? host = null)
{
    /// <summary>
    /// What a model reads for the storage argument.
    /// </summary>
    internal const string ArgumentDescription =
        "Where the record is kept: local for the database on this PC, connected for the host this installation is connected to. " +
        "Omit it to work on this PC. The IDs in the call must come from the same storage. The provider is read by this PC in both cases, " +
        "and a read of the host shows what was recorded there, without a check of access at the provider.";

    /// <summary>
    /// Composes the selection from the services of the installation.
    /// </summary>
    /// <param name="services">The services of the installation.</param>
    /// <param name="kind">The kind of installation.</param>
    /// <returns>The selection.</returns>
    internal static DesignerEvidenceStorages Compose(IServiceProvider services, InstallationKind kind)
    {
        ArgumentNullException.ThrowIfNull(services);
        DesignerEvidenceServices? connected = services.GetKeyedService<IDesignerEvidenceRecords>(DesignerStorage.Connected) is null
            ? null
            : new(services, DesignerStorage.Connected);
        return new(new(services, key: null), connected, kind == InstallationKind.Connected, services.GetService<IDesignerHostOperation>());
    }

    /// <summary>
    /// Runs one tool call on the storage that it names, inside the envelope that every Designer tool shares.
    /// </summary>
    /// <typeparam name="T">The type of the result.</typeparam>
    /// <param name="authorization">The permissions of the caller.</param>
    /// <param name="writes">Whether the call changes something.</param>
    /// <param name="storage">The storage that the call names, or <see langword="null"/> for this PC.</param>
    /// <param name="operation">The call on the services of the storage.</param>
    /// <returns>The result with its storage on a connected PC, or an error result.</returns>
    internal Task<CallToolResult> RunAsync<T>(ICapabilityAuthorization authorization, bool writes, DesignerStorage? storage,
        Func<DesignerEvidenceServices, Task<T>> operation) =>
        DesignerToolPolicy.RunResultAsync(authorization,
            writes ? [WorkspaceActions.Write, DesignerActions.Write] : [WorkspaceActions.Read, DesignerActions.Read], async () =>
            {
                DesignerStorage chosen = storage ?? DesignerStorage.Local;
                DesignerEvidenceServices services = chosen == DesignerStorage.Local
                    ? local
                    : connected ?? throw new DesignerValidationException(DesignerStorages.NotConnected);
                using IDisposable? scope = chosen == DesignerStorage.Connected ? host?.Begin() : null;
                T value = await operation(services).ConfigureAwait(false);
                return named ? DesignerStorageNamedResult.Ok(value, chosen) : ToolResults.Ok(value);
            });
}
