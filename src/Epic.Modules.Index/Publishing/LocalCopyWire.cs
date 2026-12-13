using Epic.Modules.Index.Pairing;

namespace Epic.Modules.Index.Publishing;

/// <summary>
/// Gives each name of the pairing the name that the Epic view reads for it.
/// </summary>
/// <remarks>
/// The results of the view tools have enumerations of their own, with the names of the wire. This class is the one
/// place that ties them to the enumerations of the pairing, so a member that is added there fails here and not in
/// the view.
/// </remarks>
internal static class LocalCopyWire
{
    /// <summary>
    /// Gets the wire name of a kind.
    /// </summary>
    /// <param name="kind">The kind as the pairing names it.</param>
    /// <returns>The kind as the view reads it.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="kind"/> is not a known kind.</exception>
    internal static LocalCopyKind KindOf(PairedKind kind) => kind switch
    {
        PairedKind.Index => LocalCopyKind.Index,
        PairedKind.Folder => LocalCopyKind.Folder,
        PairedKind.Document => LocalCopyKind.Document,
        PairedKind.Dossier => LocalCopyKind.Dossier,
        _ => throw new ArgumentOutOfRangeException(nameof(kind))
    };

    /// <summary>
    /// Gets the wire name of a state.
    /// </summary>
    /// <param name="state">The state as the pairing names it.</param>
    /// <returns>The state as the view reads it.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="state"/> is not a known state.</exception>
    internal static LocalCopyState StateOf(PairedState state) => state switch
    {
        PairedState.OnlyLocal => LocalCopyState.OnlyLocal,
        PairedState.OnlyOnHost => LocalCopyState.OnlyOnHost,
        PairedState.Same => LocalCopyState.Same,
        PairedState.LocalAhead => LocalCopyState.LocalAhead,
        PairedState.HostAhead => LocalCopyState.HostAhead,
        PairedState.ChangedInBoth => LocalCopyState.ChangedInBoth,
        PairedState.Clash => LocalCopyState.Clash,
        _ => throw new ArgumentOutOfRangeException(nameof(state))
    };

    /// <summary>
    /// Gets the wire name of what a run did with a thing.
    /// </summary>
    /// <param name="fate">The fate as the pairing names it.</param>
    /// <returns>The fate as the view reads it.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="fate"/> is not a known fate.</exception>
    internal static LocalCopyFate FateOf(TransferFate fate) => fate switch
    {
        TransferFate.Done => LocalCopyFate.Done,
        TransferFate.AlreadyThere => LocalCopyFate.AlreadyThere,
        TransferFate.Left => LocalCopyFate.Left,
        TransferFate.Unconfirmed => LocalCopyFate.Unconfirmed,
        _ => throw new ArgumentOutOfRangeException(nameof(fate))
    };
}
