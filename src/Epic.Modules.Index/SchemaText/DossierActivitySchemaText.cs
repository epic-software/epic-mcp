using Epic.Index;
using Epic.Mcp;

namespace Epic.Modules.Index.SchemaText;

/// <summary>
/// Holds what a model reads for the members of the records in <c>Epic.Index/Dossiers/DossierActivity.cs</c>.
/// </summary>
internal static class DossierActivitySchemaText
{
    /// <summary>
    /// Gets the text per member.
    /// </summary>
    internal static SchemaDescriptions Descriptions { get; } = new()
    {
        { (DossierActivityChange value) => value.Kind, "What changed: dossierCreated, titleUpdated, descriptionUpdated, summaryUpdated, mainPageSelected, mainPageUpdated, pageAdded, pageUpdated, guidanceUpdated, pageMoved, pageRemoved, pagesReordered, sourceAdded, sourceRemoved or revisionSaved." },
        { (DossierActivityChange value) => value.Subject, "The page title or filename the change concerns; null when it concerns the dossier as a whole." },

        { (DossierActivityEntry value) => value.RevisionId, "ID of the saved revision." },
        { (DossierActivityEntry value) => value.Sequence, "Place of the revision in the dossier history, starting at 1." },
        { (DossierActivityEntry value) => value.CreatedAtUtc, "When the revision was saved; null when the time was not recorded." },
        { (DossierActivityEntry value) => value.Changes, "What changed compared with the revision before it." },

        { (DossierActivityResult value) => value.Revisions, "At most 25 revisions, newest first." },
        { (DossierActivityResult value) => value.NextBeforeSequence, "Pass as beforeSequence to read older revisions; null when no older revision remains." }
    };
}
