using System.ComponentModel;
using Epic.Index.Pairing;

namespace Epic.Modules.Index.Publishing;

/// <summary>
/// Declares one thing of a comparison: the index, a folder, a document or a dossier, with how it stands on this PC
/// against the host.
/// </summary>
/// <param name="Kind">What kind of thing it is.</param>
/// <param name="Id">What pairs it in the two places.</param>
/// <param name="Name">What a person calls it.</param>
/// <param name="State">How it stands on this PC against the host.</param>
/// <param name="LocalRevision">The newest revision of a dossier on this PC.</param>
/// <param name="HostRevision">The newest revision of a dossier on the host.</param>
/// <param name="Folder">The folder of a document.</param>
/// <param name="Note">What clashes.</param>
/// <param name="ClashKey">The key shared by both sides of one filename clash.</param>
/// <param name="Title">The title that a publish would send along.</param>
/// <param name="Description">The description that a publish would send along.</param>
internal sealed record LocalCopyThing(
    [property: Description("What kind of thing it is.")] LocalCopyKind Kind,
    [property: Description("What pairs it in the two places: the short key of an index, the name of a folder, the ID of a document, or the ID of a dossier.")] string Id,
    [property: Description("What a person calls it: the title of an index or a dossier, the name of a folder, the filename of a document.")] string Name,
    [property: Description("How it stands on this PC against the host.")] LocalCopyState State,
    [property: Description("For a dossier that this PC holds, the ID of its newest revision there; otherwise null.")] Guid? LocalRevision,
    [property: Description("For a dossier that the host holds, the ID of its newest revision there; otherwise null.")] Guid? HostRevision,
    [property: Description("For a document, the name of the folder that holds it; otherwise null.")] string? Folder,
    [property: Description("For a clash, what clashes, in one sentence; otherwise null.")] string? Note,
    [property: Description("The same key for the two documents of a filename clash, otherwise null.")] string? ClashKey,
    [property: Description("The outgoing title for an index or document in wouldSend. Null for an inferred document title and for everything else.")] string? Title,
    [property: Description("The outgoing description for an index or document in wouldSend. Null when absent and for everything else.")] string? Description)
{
    /// <summary>
    /// Projects one thing of a comparison.
    /// </summary>
    /// <param name="thing">The thing as the pairing reports it.</param>
    /// <param name="outgoing">Whether the plan includes this item in the transfer.</param>
    /// <returns>The thing as the view reads it.</returns>
    internal static LocalCopyThing From(PairedThing thing, bool outgoing)
    {
        ArgumentNullException.ThrowIfNull(thing);
        ThingDetails? sent = outgoing ? thing.Details : null;
        return new(LocalCopyWire.KindOf(thing.Kind), thing.Id, thing.Name, LocalCopyWire.StateOf(thing.State), thing.LocalRevision,
            thing.HostRevision, thing.Folder, thing.Note, thing.ClashKey, sent?.Title,
            string.IsNullOrEmpty(sent?.Description) ? null : sent.Description);
    }
}
