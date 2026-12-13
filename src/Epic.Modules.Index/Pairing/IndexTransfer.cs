using Epic.Index;

namespace Epic.Modules.Index.Pairing;

/// <summary>
/// Names what a fetch or a publish did with one thing.
/// </summary>
internal enum TransferFate
{
    /// <summary>
    /// This run stored it in the place it was going to.
    /// </summary>
    Done,

    /// <summary>
    /// The place it was going to already held it, so nothing was stored twice.
    /// </summary>
    AlreadyThere,

    /// <summary>
    /// It was left as it is. The step says why.
    /// </summary>
    Left
}

/// <summary>
/// Reports one thing of a fetch or a publish and what happened to it.
/// </summary>
/// <param name="Kind">What kind of thing it is.</param>
/// <param name="Id">What pairs it, as <see cref="PairedThing.Id"/> holds it.</param>
/// <param name="Name">What a person calls it.</param>
/// <param name="Fate">What the run did with it.</param>
/// <param name="Reason">For a thing that was left, why, in one sentence; otherwise <see langword="null"/>.</param>
/// <param name="PreviousRevision">For a dossier, the newest revision in the place it was going to before the run; otherwise <see langword="null"/>.</param>
/// <param name="Revision">For a dossier that was stored or was already there, its newest revision in that place after the run; otherwise <see langword="null"/>.</param>
internal sealed record TransferStep(PairedKind Kind, string Id, string Name, TransferFate Fate, string? Reason = null,
    Guid? PreviousRevision = null, Guid? Revision = null);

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
