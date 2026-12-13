using Epic.Index.Data.Remote.Api;

namespace Epic.Index.Data.Remote.Refusals;

/// <summary>
/// What local Epic says when a host refuses an operation on a dossier.
/// </summary>
/// <remarks>
/// The local storage names the one rule that a draft breaks. A host does the same in its message, which is not shown
/// (<see cref="IndexApiRefusals"/>), so these sentences name what to check.
/// </remarks>
internal static class DossierRefusals
{
    private const string NoDossier = "The host does not have this dossier in this index.";
    private const string InvalidRead = "The host refused the values of this read. Check the workspace ID, the index key and the IDs of the dossier.";
    private const string ChangedUnderARead = "The host could not give this dossier in its present state. Read it again.";

    internal static IndexApiRefusals List { get; } = new(
        "The host refused this request for the dossiers of the index. Read the list again from the start.",
        "The host does not have this index.",
        "The host could not give the dossiers of this index in their present state. Read the list again.");

    internal static IndexApiRefusals Read { get; } = new(InvalidRead,
        "The host does not have this dossier, or not this revision of it, in this index.", ChangedUnderARead);

    internal static IndexApiRefusals ReadPage { get; } = new(InvalidRead,
        "The host does not have this page in this dossier revision.", ChangedUnderARead);

    internal static IndexApiRefusals ReadSource { get; } = new(InvalidRead,
        "The host does not have this document as a source of this dossier revision.", ChangedUnderARead);

    internal static IndexApiRefusals ReadDraft { get; } = new(InvalidRead, NoDossier, ChangedUnderARead);

    internal static IndexApiRefusals ReadActivity { get; } = new(
        "The host refused the values of this read. Check the IDs, and read older revisions with the number that the result before named.",
        NoDossier, ChangedUnderARead);

    internal static IndexApiRefusals Save { get; } = new(
        "The host refused the values of this dossier. Check that every ID is given once, that every embed position lies in its page, that every "
        + "statement is embedded, that every source is a document of this index on the host, and that every cited passage is in its source word for word.",
        "The host does not have this index, or it has the index and not the dossier that this draft changes. Save the draft to the storage it was "
        + "read from, or leave out expectedRevisionId to make the dossier on the host.",
        "The host did not save this dossier: it changed there since it was loaded, or its revision ID or that of a statement was "
        + "already used for other content. Load the current dossier from the host, and give changed content a new revision ID.",
        "The host did not confirm this save, so local Epic does not know whether it was stored. Repeat it with the same draft and the same "
        + "revision ID: a save that was stored is not stored twice.");

    internal static IndexApiRefusals Upload { get; } = new(
        "The host refused the values of this upload. Check the IDs, the filename, the title and the content: UTF-8 Markdown of at most 10 MiB, given once.",
        "The host does not have this index, this dossier or this folder.",
        "The host did not store this upload: its revision ID was already used for another request, the folder already holds a document with this "
        + "filename, or the dossier needs an executive summary or has a different one.",
        "The host did not confirm this upload, so local Epic does not know whether it was stored. Repeat it with the same upload revision ID and "
        + "the same content: an upload that was stored is not stored twice.");
}
