using System.Text.Json;
using Epic.Index;
using Epic.Testing;

namespace Epic.UnitTests.IndexRemote;

/// <summary>
/// One dossier and one document as a host answers them, for the tests of the operations beyond the first slice
/// against a scripted host.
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

    internal static DossierDraft Draft { get; } = new(Dossier, Revision, null, "Plan", "What to do", "In short",
        new(Page, "Overview", "Main ", [new(s_statement, 5)]), [], [Document], [Statement]);

    internal static DossierActivityResult Activity { get; } = new(
        [new(Revision, 4, null, [new("titleUpdated", "Plan")]), new(Other, 3, null, [new("dossierCreated")])], 3);

    internal static IndexDocument DocumentEntry { get; } = new(Document, Other, "Evidence", "", 10, "evidence.md");

    internal static AdmitDocumentCommand Admit { get; } =
        new(new(Workspace, Key), Document, "Sources", "evidence.md", "Evidence", null, "IyBFdmlkZW5jZQ==");

    /// <summary>
    /// Gets the names of the operations that <see cref="CallAsync"/> calls: every one beyond the first slice.
    /// </summary>
    /// <returns>The names, as a host states them.</returns>
    public static IEnumerable<string> Operations() => IndexContractOperations.All.Except(IndexContractOperations.FirstSlice);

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

    internal static string Json<T>(T value) => JsonSerializer.Serialize(value, JsonSerializerOptions.Web);

    /// <summary>
    /// Calls one operation on the dossier and the document of this class.
    /// </summary>
    /// <param name="index">The connected storage.</param>
    /// <param name="operation">The name of the operation, as a host states it.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    internal static Task CallAsync(ConnectedIndex index, string operation, CancellationToken cancellationToken) => operation switch
    {
        IndexContractOperations.ListDossiers => index.Dossiers.ListDossiersAsync(Workspace, Key, cancellationToken),
        IndexContractOperations.ReadDossier => index.Dossiers.ReadDossierAsync(Workspace, Key, Dossier, null, cancellationToken),
        IndexContractOperations.ReadDossierPage => index.Dossiers.ReadDossierPageAsync(Workspace, Key, Dossier, Revision, Page, cancellationToken),
        IndexContractOperations.ReadDossierSource =>
            index.Dossiers.ReadDossierSourceAsync(Workspace, Key, Dossier, Revision, Document, cancellationToken),
        IndexContractOperations.ReadDossierDraft => index.Dossiers.EditDossierAsync(Workspace, Key, Dossier, cancellationToken),
        IndexContractOperations.ReadDossierActivity => index.Dossiers.ReadDossierActivityAsync(Workspace, Key, Dossier, null, cancellationToken),
        IndexContractOperations.SaveDossier => index.Dossiers.SaveDossierAsync(Workspace, Key, Draft, cancellationToken),
        IndexContractOperations.UploadDossierSource => index.Dossiers.UploadDossierSourceAsync(Workspace, Key, Dossier, Revision, null, "notes.md",
            null, "# Notes", null, null, cancellationToken),
        IndexContractOperations.AdmitDocument => index.Documents.AdmitDocumentAsync(Admit, cancellationToken),
        IndexContractOperations.ReadDocumentOriginal => index.Documents.ReadOriginalAsync(Workspace, Key, Document, cancellationToken),
        _ => throw new InvalidOperationException($"No call is known for {operation}.")
    };
}
