namespace Epic.Index.Pairing;

/// <summary>
/// Gives one thing of a paired index its state.
/// </summary>
/// <param name="Kind">What kind of thing it is.</param>
/// <param name="Id">
/// What pairs it: the short key of an index, the name of a folder, the ID of a document, or the ID of a dossier in the
/// form with dashes.
/// </param>
/// <param name="Name">What a person calls it: the title of an index or a dossier, the name of a folder, the filename of a document.</param>
/// <param name="State">How it stands on this PC against the host.</param>
/// <param name="LocalRevision">For a dossier that this PC holds, its newest revision there; otherwise <see langword="null"/>.</param>
/// <param name="HostRevision">For a dossier that the host holds, its newest revision there; otherwise <see langword="null"/>.</param>
/// <param name="Folder">For a document, the name of the folder that holds it; otherwise <see langword="null"/>.</param>
/// <param name="Note">For a clash, what clashes, in one sentence; otherwise <see langword="null"/>.</param>
public sealed record PairedThing(PairedKind Kind, string Id, string Name, PairedState State, Guid? LocalRevision = null,
    Guid? HostRevision = null, string? Folder = null, string? Note = null)
{
    /// <summary>
    /// Gets what goes with the thing to the other place: for an index, and for a document that one place holds and that
    /// does not clash. Otherwise <see langword="null"/>.
    /// </summary>
    public ThingDetails? Details { get; init; }

    /// <summary>
    /// Gets, for a document that only one place holds and that clashes with another document of the same name in the other,
    /// which place that is: <see cref="PairedState.OnlyLocal"/> or <see cref="PairedState.OnlyOnHost"/>. Otherwise
    /// <see langword="null"/>.
    /// </summary>
    /// <remarks>
    /// Such a clash is two things of a comparison, one for each document. A publish leaves the local one and a fetch the
    /// one of the host. Neither ever set out to carry the other.
    /// </remarks>
    internal PairedState? HeldOnly { get; init; }

    /// <summary>
    /// Gets the local document ID shared by the two rows of a filename clash. Other rows have no clash key.
    /// </summary>
    public string? ClashKey { get; init; }

    /// <summary>
    /// Gets whether a document that only this PC holds is larger than the host takes. Only a plan finds that out.
    /// </summary>
    internal bool IsTooLargeForTheHost { get; init; }

    /// <summary>
    /// Gets the digest of the bytes this PC would send, when a publish plan checked them.
    /// </summary>
    internal string? DocumentDigest { get; init; }

    /// <summary>
    /// Binds approval to the outgoing draft even if a restored database reuses a revision ID.
    /// </summary>
    internal string? DossierDigest { get; init; }
}
