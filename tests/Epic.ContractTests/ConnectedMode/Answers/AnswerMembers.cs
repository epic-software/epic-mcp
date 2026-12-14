using Epic.Index;

namespace Epic.ContractTests.ConnectedMode.Answers;

/// <summary>
/// Names the members of a host's answer that local Epic takes as the host gives them, because nothing in the request
/// tells what they have to be.
/// </summary>
/// <remarks>
/// An entry is a decision: a person or a model may see whatever the host puts there. Before adding one, look whether
/// the request names the value, or whether a later write sends it back. Then it is a check that is missing.
/// </remarks>
internal static class AnswerMembers
{
    internal const string Taken = "taken";
    internal const string Refused = "refused";
    internal const string Unknown = "unknown";

    private static readonly Dictionary<string, string[]> s_taken = new()
    {
        // A list is what the host has. It names the workspaces, the indexes and the documents in the first place.
        // A page without "next" is read as the last one, as the fixtures of the first hosts had it.
        [IndexContractOperations.Catalog] =
        [
            .. Emptied("workspaces", "indexes"), LeftOut("next"),
            .. Another("workspaces[].id", "workspaces[].code", "workspaces[].name"),
            .. Another("indexes[].workspaceId", "indexes[].shortKey", "indexes[].title", "indexes[].description")
        ],
        [IndexContractOperations.Sources] =
        [
            .. Emptied("documents"), LeftOut("next"),
            .. Another("folders[].name", "documents[].id", "documents[].title", "documents[].description", "documents[].size",
                "documents[].originalFileName")
        ],
        [IndexContractOperations.ListDossiers] =
        [
            .. Emptied("dossiers"), LeftOut("next"),
            .. Another("dossiers[].id", "dossiers[].revisionId", "dossiers[].title", "dossiers[].description")
        ],

        // The host makes these IDs, and it may tidy up a title. "created" tells whether it had the content already.
        [IndexContractOperations.CreateIndex] = [.. Another("title", "description")],
        [IndexContractOperations.CreateFolder] = [.. Another("id")],
        [IndexContractOperations.Upload] = [.. Another("receipt.documentId", "created")],
        [IndexContractOperations.AdmitDocument] = [.. Another("document.folderId", "document.title", "document.description", "created")],
        [IndexContractOperations.SaveDossier] = [.. Another("title", "description")],
        [IndexContractOperations.UploadDossierSource] = [.. Another("title", "description")],

        // The content of a dossier is what the caller asks for. Only the IDs that the request names can be held to it.
        [IndexContractOperations.ReadDossierPage] = [.. Another("revisionId", "title", "markdown")],
        [IndexContractOperations.ReadDossier] =
        [
            .. Another("dossier.title", "dossier.description", "executiveSummary"),
            .. Another("mainPage.id", "mainPage.revisionId", "mainPage.title", "mainPage.markdown"),
            .. Statements("mainPage.statements"),
            .. Emptied("subpages", "sources"),
            .. Another("subpages[].pageId", "subpages[].revisionId", "subpages[].title", "subpages[].whenToRead", "subpages[].parentPageId",
                "subpages[].hasContent"),
            Null("subpages[].parentPageId"), LeftOut("subpages[].hasContent"),
            .. Another("sources[].id", "sources[].originalFileName", "sources[].size", "sources[].digest")
        ],
        [IndexContractOperations.ReadDossierDraft] =
        [
            .. Another("title", "description", "executiveSummary"),
            .. Another("mainPage.id", "mainPage.title", "mainPage.markdown"),
            .. Emptied("mainPage.embeds"), .. Another("mainPage.embeds[].statementRevisionId", "mainPage.embeds[].offset"),
            .. Emptied("subpages"),
            .. Another("subpages[].page.id", "subpages[].page.title", "subpages[].page.markdown", "subpages[].whenToRead"),
            // Left out, it means a page at the top level, and every draft has those.
            .. Optional("subpages[].parentPageId"),
            .. Emptied("sourceIds"), .. Another("sourceIds[]"),
            .. Statements("statements")
        ],

        // A history carries no dossier ID. Its order is checked, and a revision has no time where none was recorded.
        [IndexContractOperations.ReadDossierActivity] =
        [
            .. Another("revisions[].revisionId", "revisions[].sequence", "revisions[].createdAtUtc"), Null("revisions[].createdAtUtc"),
            .. Emptied("revisions[].changes"), .. Another("revisions[].changes[].kind"), .. Optional("revisions[].changes[].subject"),
            Null("nextBeforeSequence")
        ]
    };

    /// <summary>
    /// Lists the entries of an operation.
    /// </summary>
    /// <param name="operation">The operation.</param>
    /// <returns>Each entry as the path of the member and the kind of change.</returns>
    internal static IEnumerable<string> Of(string operation) => s_taken.GetValueOrDefault(operation, []);

    /// <summary>
    /// Tells what has to become of an answer with one change.
    /// </summary>
    /// <param name="operation">The operation.</param>
    /// <param name="change">The change.</param>
    /// <param name="writes">Whether the operation stores something on the host.</param>
    /// <param name="used">Receives the entry that decided, if one did.</param>
    /// <returns>One of the three outcomes of this class.</returns>
    internal static string Expected(string operation, AnswerChange change, bool writes, HashSet<string> used)
    {
        string entry = Entry(change.Member, change.Kind);
        if (Of(operation).Contains(entry))
        {
            used.Add(entry);
            return Taken;
        }

        // A host may add members, so one that local Epic does not know is left alone everywhere.
        return change.Kind == AnswerChange.Added ? Taken : writes ? Unknown : Refused;
    }

    private static IEnumerable<string> Statements(string path) =>
    [
        .. Emptied(path, $"{path}[].sources"),
        .. Another($"{path}[].id", $"{path}[].revisionId", $"{path}[].markdown", $"{path}[].sources[].title", $"{path}[].sources[].locator",
            $"{path}[].sources[].exactPassage", $"{path}[].sources[].retrievedAt"),
        .. Optional($"{path}[].sources[].publication"), .. Optional($"{path}[].sources[].publishedOn"),
        .. Optional($"{path}[].sources[].documentId"), .. Optional($"{path}[].sources[].passageLocation")
    ];

    private static IEnumerable<string> Optional(string member) => [LeftOut(member), Null(member), .. Another(member)];

    private static IEnumerable<string> Another(params string[] members) =>
        members.Select(static member => Entry(member, AnswerChange.OtherValue));

    private static IEnumerable<string> Emptied(params string[] members) => members.Select(static member => Entry(member, AnswerChange.Emptied));

    private static string LeftOut(string member) => Entry(member, AnswerChange.LeftOut);

    private static string Null(string member) => Entry(member, AnswerChange.Null);

    private static string Entry(string member, string kind) => $"{member}: {kind}";
}
