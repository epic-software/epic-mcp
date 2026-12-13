namespace Epic.Index.Data.Remote.Api;

/// <summary>
/// Tells whether an answer about a dossier holds a value at every place of its lists, and names documents by IDs.
/// </summary>
/// <remarks>
/// The reader of an answer refuses a member that is missing or null. It does not look inside a list, so a null between
/// the entries of a list would reach a caller that reads each entry. What can be the ID of a document is told by
/// <see cref="DocumentAnswers"/>.
/// </remarks>
internal static class DossierAnswers
{
    internal static bool IsComplete(IndexDossiersPage page) => page.Dossiers.All(static dossier => dossier is not null);

    internal static bool IsComplete(DossierRead dossier) => IsComplete(dossier.MainPage)
        && dossier.Subpages.All(static link => link is not null)
        && dossier.Sources.All(static source => source is not null && DocumentAnswers.Describes(source.Id, source.Size));

    internal static bool IsComplete(DossierPageRead page) => AreComplete(page.Statements);

    internal static bool IsComplete(DossierDraft draft) => IsComplete(draft.MainPage)
        && draft.Subpages.All(static link => link is not null && IsComplete(link.Page))
        && draft.SourceIds.All(DocumentAnswers.IsId)
        && AreComplete(draft.Statements ?? []);

    internal static bool IsComplete(DossierActivityResult activity) => activity.Revisions.All(static revision =>
        revision is not null && revision.Changes.All(static change => change is not null));

    private static bool IsComplete(DossierPageDraft page) => (page.Embeds ?? []).All(static embed => embed is not null);

    private static bool AreComplete(DossierStatementDraft[] statements) => statements.All(static statement =>
        statement is not null && statement.Sources.All(static source =>
            source is not null && (source.DocumentId is null || DocumentAnswers.IsId(source.DocumentId))));
}
