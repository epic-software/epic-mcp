using Epic.Index;
using Epic.Index.Domain;

namespace Epic.Modules.Index;

/// <summary>
/// Gives a tool the Index operations of the storage that its call names.
/// </summary>
/// <remarks>
/// <para>
/// The local storage is the database on this PC, and every installation has it. The connected storage is the host
/// that the installation is connected to, and only a connected installation has it. A read that names no storage gets
/// the installation's own: the connected storage when there is one, and the local storage otherwise. So a read that
/// names none behaves as it did before a call could name one.
/// </para>
/// <para>
/// A write has no such default on a connected installation. What a write stores on the host is read by everyone who
/// signs in there, so the call says where it goes. An installation with one storage has nothing to choose, and a
/// write that names none goes to its local storage.
/// </para>
/// <para>
/// Immutable after construction and safe for concurrent calls.
/// </para>
/// </remarks>
internal sealed class IndexStorages
{
    /// <summary>
    /// What a call for the connected storage is told on an installation that is not connected to a host.
    /// </summary>
    internal const string NotConnected =
        "This installation is not connected to a host, so it has no connected indexes. Omit storage or pass local.";

    /// <summary>
    /// What a write that names no storage is told on an installation that is connected to a host.
    /// </summary>
    internal const string WriteNamesNoStorage =
        "This installation keeps indexes in two places, so a write must say where it goes. Pass storage connected for the host, " +
        "where everyone who signs in reads what is stored, or storage local for the database on this PC. Nothing was stored.";

    /// <summary>
    /// What a write for the connected storage is told when only the local storage offers its operation.
    /// </summary>
    /// <remarks>
    /// The sentence is the one that the connected storage itself answers to a read of such an operation, so a model
    /// reads one refusal for a summary on the host, whether it reads or writes.
    /// </remarks>
    internal const string LocalOnly =
        "This Index operation is not available for connected indexes yet. Summaries work for local indexes only.";

    /// <summary>
    /// What a model reads for the storage argument of a tool that reads.
    /// </summary>
    internal const string ArgumentDescription =
        "Where the index is kept: connected for the host this installation is connected to, local for the database on this PC. " +
        "The two hold separate indexes. Omit it or pass null for the installation's own storage: connected when a host is configured, local otherwise.";

    /// <summary>
    /// What a model reads for the storage argument of a tool that writes.
    /// </summary>
    internal const string WriteArgumentDescription =
        "Where the index is kept: connected for the host this installation is connected to, where everyone who signs in reads " +
        "what is stored, or local for the database on this PC. The two hold separate indexes. An installation that is connected " +
        "to a host refuses a write that omits it. An installation without a host writes to local.";

    private readonly Dictionary<IndexStorage, IndexOperations> _offered;
    private readonly bool _connected;

    /// <summary>
    /// Creates the selection over the storages of one installation.
    /// </summary>
    /// <param name="local">The operations over the database on this PC.</param>
    /// <param name="connected">The operations over the host, or <see langword="null"/> when no host is configured.</param>
    /// <param name="hostAddress">The address of the host, or <see langword="null"/> when no host is configured.</param>
    /// <param name="signedInAs">
    /// Gives the name of the sign-in that the call in progress reached the host as, or <see langword="null"/> when no host is
    /// configured.
    /// </param>
    internal IndexStorages(IndexOperations local, IndexOperations? connected, string? hostAddress = null, Func<string?>? signedInAs = null)
    {
        ArgumentNullException.ThrowIfNull(local);
        Local = local;
        HostAddress = hostAddress;
        SignedInAs = signedInAs ?? (static () => null);
        _offered = new() { [IndexStorage.Local] = local };
        if (connected is not null)
        {
            _offered.Add(IndexStorage.Connected, connected);
        }

        _connected = connected is not null;
    }

    /// <summary>
    /// Gets the operations over the database on this PC.
    /// </summary>
    /// <remarks>
    /// Only the local storage issues a summary request, so a tool that takes a request ID and no index reads and
    /// writes here.
    /// </remarks>
    internal IndexOperations Local { get; }

    /// <summary>
    /// Gets the address of the host that the connected storage is on, or <see langword="null"/> without one.
    /// </summary>
    internal string? HostAddress { get; }

    /// <summary>
    /// Gets what names the sign-in that the call in progress reached the host as. It gives <see langword="null"/> before
    /// the first request of the call, for a sign-in without a name and without a host.
    /// </summary>
    internal Func<string?> SignedInAs { get; }

    /// <summary>
    /// Gets the operations of a storage.
    /// </summary>
    /// <param name="storage">The storage that the call names, or <see langword="null"/> for the installation's own.</param>
    /// <returns>The operations over that storage.</returns>
    /// <exception cref="IndexRuleException">The call names a storage that this installation does not have.</exception>
    internal IndexOperations For(IndexStorage? storage) => _offered[OfRead(storage)];

    /// <summary>
    /// Gets whether this installation is connected to a host, and so has the two storages that an index can be in.
    /// </summary>
    internal bool Connected => _connected;

    /// <summary>
    /// Names the storage that a read reaches.
    /// </summary>
    /// <param name="storage">The storage that the call names, or <see langword="null"/> for the installation's own.</param>
    /// <returns>The named storage, or the installation's own when the call names none.</returns>
    /// <exception cref="IndexRuleException">The call names a storage that this installation does not have.</exception>
    internal IndexStorage OfRead(IndexStorage? storage) => storage is not { } named
        ? _connected ? IndexStorage.Connected : IndexStorage.Local
        : Offered(named);

    /// <summary>
    /// Names the storage that a write reaches.
    /// </summary>
    /// <param name="storage">The storage that the call names, or <see langword="null"/> when it names none.</param>
    /// <returns>The named storage, or the local storage when the call names none and the installation has no other.</returns>
    /// <exception cref="IndexRuleException">
    /// The call names a storage that this installation does not have, or it names none on an installation that is
    /// connected to a host.
    /// </exception>
    internal IndexStorage OfWrite(IndexStorage? storage) => storage is { } named
        ? Offered(named)
        : _connected ? throw new IndexRuleException(WriteNamesNoStorage, nameof(storage)) : IndexStorage.Local;

    /// <summary>
    /// Names the storage that a write reaches when only the local storage offers its operation.
    /// </summary>
    /// <remarks>
    /// A summary request and a dossier write exist for local indexes only. The refusal for the connected storage is
    /// given here, before the write is let through to the host, so it does not draw on the budget for writes to the
    /// host. The rules of <see cref="OfWrite"/> come first: a write that names no storage on a connected
    /// installation, or a storage that the installation does not have, is told that.
    /// </remarks>
    /// <param name="storage">The storage that the call names, or <see langword="null"/> when it names none.</param>
    /// <returns>The local storage.</returns>
    /// <exception cref="IndexRuleException">
    /// The call names the connected storage or one that this installation does not have, or it names none on an
    /// installation that is connected to a host.
    /// </exception>
    internal IndexStorage OfLocalOnlyWrite(IndexStorage? storage) => OfWrite(storage) == IndexStorage.Local
        ? IndexStorage.Local
        : throw new IndexRuleException(LocalOnly);

    private IndexStorage Offered(IndexStorage storage) =>
        _offered.ContainsKey(storage) ? storage : throw new IndexRuleException(NotConnected, nameof(storage));
}
