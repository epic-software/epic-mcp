using System.Text.Json;
using Epic.Index;
using Epic.Testing;

namespace Epic.UnitTests.IndexRemote;

/// <summary>
/// One index with a folder, a document and a dossier as a host answers them, and a call of every operation on them, for
/// the tests against a scripted host.
/// </summary>
internal static class DossierWire
{
    /// <summary>
    /// The address of the index that every request of these tests names.
    /// </summary>
    internal const string IndexAddress = "https://epic.test/api/index/40000000-0000-0000-0000-0000000000a1/research";

    /// <summary>
    /// The address at which a host states what it offers.
    /// </summary>
    internal const string ContractAddress = "https://epic.test/api/index/contract";

    internal const string Key = "research";
    internal const string Document = "0123abcd";
    internal static readonly Guid Workspace = new("40000000-0000-0000-0000-0000000000a1");
    internal static readonly Guid Dossier = new("40000000-0000-0000-0000-0000000000d1");
    internal static readonly Guid Revision = new("40000000-0000-0000-0000-0000000000d2");
    internal static readonly Guid Page = new("40000000-0000-0000-0000-0000000000d3");
    internal static readonly Guid Other = new("40000000-0000-0000-0000-0000000000df");
    private static readonly Guid s_statement = new("40000000-0000-0000-0000-0000000000d4");

    internal static DossierEntry Entry { get; } = new(Dossier, Revision, "Plan", "What to do");

    internal static DossierStatementDraft Statement { get; } = new(s_statement, s_statement, "Claim",
        [new("Evidence", "evidence.md", "A passage.", new(2026, 12, 1, 0, 0, 0, TimeSpan.Zero), DocumentId: Document)]);

    internal static DossierPageRead PageRead { get; } = new(Page, Revision, "Overview", "Main Claim", [Statement]);

    internal static DossierRead Read { get; } = new(Entry, "In short", PageRead, [new(Page, Revision, "Overview", "", null)],
        [new(Document, "evidence.md", 10, "AB")]);

    /// <summary>
    /// Gets the draft that a host gives of the saved dossier: the next save follows the revision it was read at.
    /// </summary>
    internal static DossierDraft Draft { get; } = new(Dossier, Revision, Revision, "Plan", "What to do", "In short",
        new(Page, "Overview", "Main ", [new(s_statement, 5)]), [], [Document], [Statement]);

    /// <summary>
    /// Gets the draft that a caller sends for a dossier that is not there yet, so it follows no revision.
    /// </summary>
    internal static DossierDraft NewDraft { get; } = Draft with { ExpectedRevisionId = null };

    internal static DossierActivityResult Activity { get; } = new(
        [new(Revision, 4, null, [new("titleUpdated", "Plan")]), new(Other, 3, null, [new("dossierCreated")])], 3);

    internal static IndexEntry IndexEntry { get; } = new(Workspace, Key, "Research", "Notes");

    internal static IndexFolder FolderEntry { get; } = new(Other, Workspace, Key, "Sources");

    internal static IndexDocument DocumentEntry { get; } = new(Document, Other, "Evidence", "", 10, "evidence.md");

    internal static UploadCommand Upload { get; } =
        new(Revision, new(Workspace, Key), Other, "evidence.md", null, "Evidence", null, "# Evidence");

    internal static UploadReceipt Receipt { get; } = new(Revision, new(Workspace, Key), Document, Other, "evidence.md", 10);

    internal static AdmitDocumentCommand Admit { get; } =
        new(new(Workspace, Key), Document, "Sources", "evidence.md", "Evidence", null, "IyBFdmlkZW5jZQ==");

    /// <summary>
    /// Gets the names of the operations beyond the first slice on Index data. The view ticket is not one of them: a host
    /// that does not state it issues no ticket and refuses nothing, which <c>RemoteIndexViewTicketTests</c> covers.
    /// </summary>
    /// <returns>The names, as a host states them.</returns>
    public static IEnumerable<string> Operations() =>
        IndexContractOperations.All.Except(IndexContractOperations.FirstSlice).Except([IndexContractOperations.IssueViewTicket]);

    /// <summary>
    /// Gets the names of the operations beyond the first slice that write.
    /// </summary>
    /// <returns>The names, as a host states them.</returns>
    public static IEnumerable<string> Writes() =>
        [IndexContractOperations.SaveDossier, IndexContractOperations.UploadDossierSource, IndexContractOperations.AdmitDocument];

    /// <summary>
    /// Gets the names of the operations beyond the first slice that read.
    /// </summary>
    /// <returns>The names, as a host states them.</returns>
    public static IEnumerable<string> Reads() => Operations().Except(Writes());

    /// <summary>
    /// A host whose first answer states every operation.
    /// </summary>
    internal static ScriptedHost Host() => Host(IndexContractOperations.All);

    /// <summary>
    /// A host whose first answer states the given operations.
    /// </summary>
    internal static ScriptedHost Host(IReadOnlyList<string> offered) => new ScriptedHost().Answer(200, Json(new IndexContract(1, offered)));

    /// <summary>
    /// A host that waits for the request of one operation. Local Epic asks first what the host offers when the
    /// operation is beyond the first slice, so that answer is scripted then.
    /// </summary>
    /// <param name="operation">The name of the operation, as a host states it.</param>
    internal static ScriptedHost HostOf(string operation) =>
        IndexContractOperations.FirstSlice.Contains(operation) ? new ScriptedHost() : Host();

    internal static string Json<T>(T value) => JsonSerializer.Serialize(value, JsonSerializerOptions.Web);

    /// <summary>
    /// Gets the media type of the good answer to an operation.
    /// </summary>
    /// <param name="operation">The name of the operation, as a host states it.</param>
    internal static string MediaType(string operation) => operation switch
    {
        IndexContractOperations.ReadDocument or IndexContractOperations.ReadDossierSource => "text/markdown; charset=utf-8",
        IndexContractOperations.ReadDocumentOriginal => "application/octet-stream",
        _ => "application/json; charset=utf-8"
    };

    /// <summary>
    /// Gets a good answer to <see cref="CallAsync"/> that holds a text where the request names nothing.
    /// </summary>
    /// <param name="operation">The name of the operation, as a host states it.</param>
    /// <param name="text">
    /// The text: the title or the body of what is read. The answers about a new folder and an upload hold no text that
    /// the request leaves open, so it stands there in a member that local Epic does not know.
    /// </param>
    internal static string Answer(string operation, string text) => operation switch
    {
        IndexContractOperations.Catalog =>
            Json(new IndexCatalogPage([new(Workspace, "lab", "Laboratory")], [IndexEntry with { Title = text }])),
        IndexContractOperations.Sources => Json(new IndexSourcesPage([FolderEntry], [DocumentEntry with { Title = text }])),
        IndexContractOperations.CreateIndex => Json(IndexEntry with { Title = text }),
        IndexContractOperations.CreateFolder => WithAnUnknownMember(Json(FolderEntry), text),
        IndexContractOperations.Upload => WithAnUnknownMember(Json(new UploadResult(Receipt, true)), text),
        IndexContractOperations.ReadDocument or IndexContractOperations.ReadDossierSource or IndexContractOperations.ReadDocumentOriginal => text,
        IndexContractOperations.ListDossiers => Json(new IndexDossiersPage([Entry with { Title = text }])),
        IndexContractOperations.ReadDossier => Json(Read with { ExecutiveSummary = text }),
        IndexContractOperations.ReadDossierPage => Json(PageRead with { Markdown = text }),
        IndexContractOperations.ReadDossierDraft => Json(Draft with { Description = text }),
        IndexContractOperations.ReadDossierActivity =>
            Json(Activity with { Revisions = [Activity.Revisions[0] with { Changes = [new("titleUpdated", text)] }, Activity.Revisions[1]] }),
        IndexContractOperations.SaveDossier or IndexContractOperations.UploadDossierSource => Json(Entry with { Title = text }),
        IndexContractOperations.AdmitDocument => Json(new AdmitDocumentResult(DocumentEntry with { Title = text }, true)),
        _ => throw new InvalidOperationException($"No answer is known for {operation}.")
    };

    /// <summary>
    /// Calls one operation on the index, the dossier and the document of this class.
    /// </summary>
    /// <param name="index">The connected storage.</param>
    /// <param name="operation">The name of the operation, as a host states it.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    internal static Task CallAsync(ConnectedIndex index, string operation, CancellationToken cancellationToken) => operation switch
    {
        IndexContractOperations.Catalog => index.Catalogs.CatalogAsync(cancellationToken),
        IndexContractOperations.Sources => index.Catalogs.SourcesAsync(Workspace, Key, cancellationToken),
        IndexContractOperations.CreateIndex => index.Catalogs.CreateIndexAsync(Workspace, Key, "Research", "Notes", cancellationToken),
        IndexContractOperations.CreateFolder => index.Catalogs.CreateFolderAsync(Workspace, Key, "Sources", cancellationToken),
        IndexContractOperations.Upload => index.Documents.UploadAsync(Upload, cancellationToken),
        IndexContractOperations.ReadDocument => index.Documents.ReadMarkdownAsync(Workspace, Key, Document, cancellationToken),
        IndexContractOperations.ListDossiers => index.Dossiers.ListDossiersAsync(Workspace, Key, cancellationToken),
        IndexContractOperations.ReadDossier => index.Dossiers.ReadDossierAsync(Workspace, Key, Dossier, null, cancellationToken),
        IndexContractOperations.ReadDossierPage => index.Dossiers.ReadDossierPageAsync(Workspace, Key, Dossier, Revision, Page, cancellationToken),
        IndexContractOperations.ReadDossierSource =>
            index.Dossiers.ReadDossierSourceAsync(Workspace, Key, Dossier, Revision, Document, cancellationToken),
        IndexContractOperations.ReadDossierDraft => index.Dossiers.EditDossierAsync(Workspace, Key, Dossier, cancellationToken),
        IndexContractOperations.ReadDossierActivity => index.Dossiers.ReadDossierActivityAsync(Workspace, Key, Dossier, null, cancellationToken),
        IndexContractOperations.SaveDossier => index.Dossiers.SaveDossierAsync(Workspace, Key, NewDraft, cancellationToken),
        IndexContractOperations.UploadDossierSource => index.Dossiers.UploadDossierSourceAsync(Workspace, Key, Dossier, Revision, null, "notes.md",
            null, "# Notes", null, null, cancellationToken),
        IndexContractOperations.AdmitDocument => index.Documents.AdmitDocumentAsync(Admit, cancellationToken),
        IndexContractOperations.ReadDocumentOriginal => index.Documents.ReadOriginalAsync(Workspace, Key, Document, cancellationToken),
        _ => throw new InvalidOperationException($"No call is known for {operation}.")
    };

    private static string WithAnUnknownMember(string record, string text) => $$"""{{{record[1..^1]}},"addedLater":{{Json(text)}}}""";
}
