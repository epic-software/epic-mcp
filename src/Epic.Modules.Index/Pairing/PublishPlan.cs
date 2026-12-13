using Epic.Index;

namespace Epic.Modules.Index.Pairing;

/// <summary>
/// Says what a publish would send to the host and what it would leave, for one comparison.
/// </summary>
/// <remarks>
/// A plan is computed and not stored, and it has no clock: it is valid for as long as the same comparison gives the
/// same digest. A publish computes the plan again and refuses when the digest differs, so the scope and the choice
/// cannot differ between a preview and a publish.
/// </remarks>
/// <param name="Index">The index the plan is for.</param>
/// <param name="DossierId">The one dossier the plan is for, or <see langword="null"/> for the whole index.</param>
/// <param name="PublishMine">
/// For one dossier that changed in both places: whether the local version goes to the host as the next revision there.
/// </param>
/// <param name="Digest">The digest of the comparison and the choice, as 64 uppercase hexadecimal characters.</param>
/// <param name="WouldSend">What a publish would send, in the order it would send it.</param>
/// <param name="WouldLeave">What differs and a publish would leave, each with the reason.</param>
/// <param name="Comparison">The comparison the plan was computed from.</param>
internal sealed record PublishPlan(IndexDestination Index, Guid? DossierId, bool PublishMine, string Digest,
    IReadOnlyList<TransferStep> WouldSend, IReadOnlyList<TransferStep> WouldLeave, IndexComparison Comparison)
{
    /// <summary>
    /// Gets the plan as the one string that a publish takes.
    /// </summary>
    public string Text => PublishPlanText.Write(new(Index, DossierId, PublishMine, Digest));

    /// <summary>
    /// Gets what goes to the host along with a thing that the plan sends, beside its name and its content.
    /// </summary>
    /// <param name="step">A step of the plan.</param>
    /// <returns>
    /// The title and the description of an index or a document that only this PC holds, or <see langword="null"/> for
    /// anything else.
    /// </returns>
    internal ThingDetails? DetailsOf(TransferStep step)
    {
        ArgumentNullException.ThrowIfNull(step);
        return Comparison.Things.FirstOrDefault(thing =>
            thing.Kind == step.Kind && thing.State == PairedState.OnlyLocal && string.Equals(thing.Id, step.Id, StringComparison.Ordinal))?.Details;
    }
}
