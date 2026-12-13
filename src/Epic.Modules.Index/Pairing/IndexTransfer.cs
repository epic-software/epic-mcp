using Epic.Index;

namespace Epic.Modules.Index.Pairing;

/// <summary>
/// Reports a fetch or a publish: every thing in its scope that differed and what happened to it.
/// </summary>
/// <remarks>
/// A run goes in the order folders, documents, dossiers, and nothing it stored is undone. A run that could not go on
/// keeps what it stored, reports the rest as left and names what stopped it.
/// </remarks>
/// <param name="Index">The index the run was for.</param>
/// <param name="DossierId">The one dossier the run was for, or <see langword="null"/> for the whole index.</param>
/// <param name="Steps">Every thing in scope that differed, in the order of the run.</param>
/// <param name="Stopped">The failure that stopped the run before its last step, or <see langword="null"/> when it ran to its end.</param>
internal sealed record IndexTransfer(IndexDestination Index, Guid? DossierId, IReadOnlyList<TransferStep> Steps, Exception? Stopped = null)
{
    /// <summary>
    /// Gets whether this run stored at least one thing.
    /// </summary>
    public bool StoredSomething => Steps.Any(step => step.Fate == TransferFate.Done);
}
