using Epic.Index;

namespace Epic.Modules.Index.Pairing;

/// <summary>
/// States how an index on this PC stands against the index of the same workspace and short key on the host.
/// </summary>
/// <remarks>
/// It is computed for each call and stored nowhere. Computing it writes nothing in either place. A comparison of one
/// dossier holds that dossier, the documents it names as sources and their folders.
/// </remarks>
/// <param name="Index">The workspace ID and the short key that pair the two.</param>
/// <param name="DossierId">The one dossier that was compared, or <see langword="null"/> for the whole index.</param>
/// <param name="OnThisPc">Whether the local storage holds the index.</param>
/// <param name="OnTheHost">Whether the host holds the index.</param>
/// <param name="WorkspaceOnThisPc">Whether this PC has a workspace with that ID, which a local copy needs.</param>
/// <param name="WorkspaceOnTheHost">Whether the host has a workspace with that ID, which a publish needs.</param>
/// <param name="Things">The index, its folders, its documents and its dossiers, each with its state.</param>
internal sealed record IndexComparison(IndexDestination Index, Guid? DossierId, bool OnThisPc, bool OnTheHost, bool WorkspaceOnThisPc,
    bool WorkspaceOnTheHost, IReadOnlyList<PairedThing> Things)
{
    /// <summary>
    /// Gets the address of the host that was compared with, or <see langword="null"/> when the composition names none.
    /// </summary>
    /// <remarks>
    /// The digest of a plan covers it, so the plan and the kept receipt of a publish belong to one host. An
    /// installation can be connected to another host later and keep its database.
    /// </remarks>
    internal string? HostAddress { get; init; }

    /// <summary>
    /// Gets the name of the sign-in that the host was read as, or <see langword="null"/> when the sign-in has none.
    /// </summary>
    /// <remarks>
    /// The digest of a plan covers it too. A client can call again with the person's yes, or the view after its dialog, and
    /// by then somebody else can have signed in on this PC. The plan then no longer holds, so nothing is sent as a person
    /// who was not asked.
    /// </remarks>
    internal string? SignIn { get; init; }
}
