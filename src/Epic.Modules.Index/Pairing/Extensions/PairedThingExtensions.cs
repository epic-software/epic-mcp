namespace Epic.Modules.Index.Pairing;

/// <summary>
/// Writes the step of a fetch or a publish for a thing of a comparison.
/// </summary>
internal static class PairedThingExtensions
{
    /// <summary>
    /// Plans a step for a thing, as what a run would do with it.
    /// </summary>
    /// <param name="thing">The thing of the comparison.</param>
    /// <param name="previousRevision">For a dossier, the newest revision in the place it goes to, or <see langword="null"/>.</param>
    /// <param name="revision">For a dossier, the revision the run would store, or <see langword="null"/>.</param>
    /// <returns>The step, with the fate of a step that was carried out.</returns>
    internal static TransferStep ToStep(this PairedThing thing, Guid? previousRevision = null, Guid? revision = null) =>
        new(thing.Kind, thing.Id, thing.Name, TransferFate.Done, null, previousRevision, revision) { Folder = thing.Folder };
}
