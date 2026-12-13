namespace Epic.Modules.Index.Pairing;

/// <summary>
/// Reports one thing of a fetch or a publish and what happened to it.
/// </summary>
/// <param name="Kind">What kind of thing it is.</param>
/// <param name="Id">What pairs it, as <see cref="PairedThing.Id"/> holds it.</param>
/// <param name="Name">What a person calls it.</param>
/// <param name="Fate">What the run did with it.</param>
/// <param name="Reason">
/// For a thing that was left, why, and for one whose answer was lost, how to find out whether it was stored, in one
/// sentence; otherwise <see langword="null"/>.
/// </param>
/// <param name="PreviousRevision">For a dossier, the newest revision in the place it was going to before the run; otherwise <see langword="null"/>.</param>
/// <param name="Revision">For a dossier that was stored or was already there, its newest revision in that place after the run; otherwise <see langword="null"/>.</param>
internal sealed record TransferStep(PairedKind Kind, string Id, string Name, TransferFate Fate, string? Reason = null,
    Guid? PreviousRevision = null, Guid? Revision = null)
{
    /// <summary>
    /// Gets the name of the folder of a document, or <see langword="null"/> for another kind. Two documents of one index can
    /// have one filename, and the folder tells them apart.
    /// </summary>
    internal string? Folder { get; init; }
}
