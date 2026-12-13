using System.ComponentModel;
using Epic.Modules.Index.Pairing;

namespace Epic.Modules.Index.Publishing;

/// <summary>
/// Declares one thing of a fetch or a publish and what happened to it, or what a publish would do with it.
/// </summary>
/// <param name="Kind">What kind of thing it is.</param>
/// <param name="Id">What pairs it in the two places.</param>
/// <param name="Name">What a person calls it.</param>
/// <param name="Fate">What the run did with it.</param>
/// <param name="Reason">Why it was left, or how to find out whether it was stored.</param>
/// <param name="PreviousRevision">The newest revision of a dossier in the place it was going to, before the run.</param>
/// <param name="Revision">The newest revision of a dossier in that place after the run.</param>
/// <param name="Folder">The folder of a document.</param>
internal sealed record LocalCopyStep(
    [property: Description("What kind of thing it is.")] LocalCopyKind Kind,
    [property: Description("What pairs it in the two places: the short key of an index, the name of a folder, the ID of a document, or the ID of a dossier.")] string Id,
    [property: Description("What a person calls it: the title of an index or a dossier, the name of a folder, the filename of a document.")] string Name,
    [property: Description("What the run did with it: done when it was stored, alreadyThere when the place it was going to held it, left when it stays as it is, unconfirmed when it was sent and the answer was lost, so it may or may not be stored: compare again to find out. In wouldSend it is done: a publish would send it.")] LocalCopyFate Fate,
    [property: Description("For a thing that was left or is unconfirmed, why, in one sentence; otherwise null.")] string? Reason,
    [property: Description("For a dossier, the ID of the newest revision in the place it was going to before the run; otherwise null.")] Guid? PreviousRevision,
    [property: Description("For a dossier that was stored or was already there, the ID of its newest revision in that place after the run; otherwise null.")] Guid? Revision,
    [property: Description("For a document, the name of the folder that holds it; otherwise null.")] string? Folder)
{
    /// <summary>
    /// Projects one step of a run or of a plan.
    /// </summary>
    /// <param name="step">The step as the pairing reports it.</param>
    /// <returns>The step as the view reads it.</returns>
    internal static LocalCopyStep From(TransferStep step)
    {
        ArgumentNullException.ThrowIfNull(step);
        return new(LocalCopyWire.KindOf(step.Kind), step.Id, step.Name, LocalCopyWire.FateOf(step.Fate), step.Reason, step.PreviousRevision,
            step.Revision, string.IsNullOrEmpty(step.Folder) ? null : step.Folder);
    }
}
