namespace Epic.Index.Pairing;

/// <summary>
/// Reports a fetch or a publish: every thing in its scope that differed and what happened to it.
/// </summary>
/// <remarks>
/// A run goes in the order folders, documents, dossiers, and nothing it stored is undone. A run that could not go on
/// keeps what it stored, reports the rest as left and names what stopped it. A thing that was sent and whose answer was
/// lost is neither stored nor left: it is the last one that was sent, and it is reported as unconfirmed.
/// </remarks>
/// <param name="Index">The index the run was for.</param>
/// <param name="DossierId">The one dossier the run was for, or <see langword="null"/> for the whole index.</param>
/// <param name="Steps">Every thing in scope that differed, in the order of the run.</param>
/// <param name="Stopped">The failure that stopped the run before its last step, or <see langword="null"/> when it ran to its end.</param>
public sealed record IndexTransfer(IndexDestination Index, Guid? DossierId, IReadOnlyList<TransferStep> Steps, Exception? Stopped = null)
{
    /// <summary>
    /// Gets whether this run stored at least one thing. One that is unconfirmed does not count.
    /// </summary>
    public bool StoredSomething => Steps.Any(step => step.Fate == TransferFate.Done);

    /// <summary>
    /// Counts work left unattempted when a run stopped early.
    /// </summary>
    public int Unattempted => Steps.Count(step => step.Fate == TransferFate.Left && step.Reason == PairingTexts.RunStopped);

    /// <summary>
    /// Gets whether a storage refused a step that the run set out to do, so that a thing the person asked for was left.
    /// A thing that the comparison already left, such as a clash, does not count. False by default.
    /// </summary>
    public bool FellShort { get; init; }

    /// <summary>
    /// Gets whether a thing was left because it is not as it was compared: it changed in between, or did not arrive whole.
    /// A new comparison finds out what holds now. False by default.
    /// </summary>
    public bool ComparisonPassed { get; init; }
}
