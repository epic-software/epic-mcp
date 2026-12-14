using System.Text;
using Epic.Database.Migrations;
using Epic.Index;
using Epic.Index.Domain;
using Epic.Testing;
using Epic.Workspace.Contracts;
using Epic.Workspace.Data.Sql;
using Microsoft.EntityFrameworkCore;

namespace Epic.ContractTests.LocalIndexStorage;

/// <summary>
/// Holds the local SQL storage to the rules of admitting a document under the ID a caller gives it.
/// </summary>
/// <remarks>
/// Each test admits through the application operation, so the admission rules and the store run as a fetch or a
/// publish runs them, against a database of its own in a temporary directory.
/// </remarks>
[Property("Requirement", "module-data-sql")]
public sealed class IndexDocumentAdmissionByIdTests : IDisposable
{
    private const string Index = "research";
    private const string Folder = "Sources";
    private const string Document = "7k3m9q2d";
    private const string OtherDocument = "7k3m9q2e";
    private const string FileName = "Evidence.md";
    private const string Passage = "An exact passage.";

    private static readonly Guid s_workspace = CatalogSeed.Workspace;

    private readonly TemporaryDirectory _directory = new();
    private string Database => Path.Combine(_directory.Path, "epic.db");

    public void Dispose() => _directory.Dispose();

    [Test]
    public async Task AdmitDocument_IdTheIndexDoesNotHold_StoresExactlyTheBytesGiven(CancellationToken cancellationToken)
    {
        // Arrange
        (IndexTestApplication app, Guid folder) = await PrepareAsync(cancellationToken);
        const string text = "# Evidence\r\n" + Passage + "\n";
        byte[] bytes = WithByteOrderMark(text);

        // Act
        AdmitDocumentResult actual = await app.Documents.AdmitDocumentAsync(Command(bytes), cancellationToken);

        // Assert
        await Assert.That(actual.Created).IsTrue();
        await Assert.That(actual.Document).IsEqualTo(new IndexDocument(Document, folder, "Evidence", "", bytes.Length, FileName));
        byte[] original = await app.Documents.ReadOriginalAsync(s_workspace, Index, Document, cancellationToken);
        await Assert.That(Convert.ToHexString(original)).IsEqualTo(Convert.ToHexString(bytes));
        await Assert.That(await app.Documents.ReadMarkdownAsync(s_workspace, Index, Document, cancellationToken)).IsEqualTo(text);
        IndexDocument listed = await Assert.That((await app.Catalogs.SourcesAsync(s_workspace, Index, cancellationToken)).Documents).HasSingleItem();
        await Assert.That(listed).IsEqualTo(actual.Document);
        // The ID is the identity of the document, so no receipt of an upload is kept for it.
        await Assert.That(await CountAsync("IndexUploadReceipts", cancellationToken)).IsEqualTo(0);
    }

    [Test]
    public async Task AdmitDocument_SameIdAndContentAgain_AnswersAlreadyThereAndStoresNothingTwice(CancellationToken cancellationToken)
    {
        // Arrange
        (IndexTestApplication app, _) = await PrepareAsync(cancellationToken);
        byte[] bytes = WithByteOrderMark(Passage);
        AdmitDocumentResult first = await app.Documents.AdmitDocumentAsync(Command(bytes), cancellationToken);

        // Act
        AdmitDocumentResult actual = await app.Documents.AdmitDocumentAsync(Command(bytes), cancellationToken);

        // Assert
        await Assert.That(first.Created).IsTrue();
        await Assert.That(actual.Created).IsFalse();
        await Assert.That(actual.Document).IsEqualTo(first.Document);
        await Assert.That(await CountAsync("IndexDocuments", cancellationToken)).IsEqualTo(1);
        await Assert.That(await CountAsync("IndexDocumentPayloads", cancellationToken)).IsEqualTo(1);
    }

    /// <summary>
    /// A document does not change, so the ID and the content tell a repeat. What else the repeat names is not stored.
    /// </summary>
    /// <param name="cancellationToken">Cancels the calls when the test run stops.</param>
    [Test]
    [EpicRequirement("REQ-C14")]
    [Arguments(Folder)]
    [Arguments("Absent folder")]
    public async Task AdmitDocument_RepeatThatNamesAnotherDestination_AnswersTheDocumentAsTheStoreHoldsIt(string destination,
        CancellationToken cancellationToken)
    {
        // Arrange
        (IndexTestApplication app, _) = await PrepareAsync(cancellationToken);
        byte[] bytes = Encoding.UTF8.GetBytes(Passage);
        AdmitDocumentResult first = await app.Documents.AdmitDocumentAsync(Command(bytes), cancellationToken);

        // Act
        AdmitDocumentResult actual = await app.Documents.AdmitDocumentAsync(
            Command(bytes) with { Folder = destination, FileName = "Renamed.md", Title = "Another title", Description = "Another description" },
            cancellationToken);

        // Assert
        await Assert.That(actual.Created).IsFalse();
        await Assert.That(actual.Document).IsEqualTo(first.Document);
        IndexDocument listed = await Assert.That((await app.Catalogs.SourcesAsync(s_workspace, Index, cancellationToken)).Documents).HasSingleItem();
        await Assert.That(listed).IsEqualTo(first.Document);
    }

    [Test]
    [EpicRequirement("REQ-C14")]
    [Arguments(Folder)]
    [Arguments("Absent folder")]
    public async Task AdmitDocument_SameIdWithOtherContent_IsAConflictThatNamesTheId(string destination, CancellationToken cancellationToken)
    {
        // Arrange
        (IndexTestApplication app, _) = await PrepareAsync(cancellationToken);
        byte[] bytes = Encoding.UTF8.GetBytes(Passage);
        await app.Documents.AdmitDocumentAsync(Command(bytes), cancellationToken);

        // Act
        Func<Task> act = () => app.Documents.AdmitDocumentAsync(
            Command(Encoding.UTF8.GetBytes("Other content.")) with { Folder = destination }, cancellationToken);

        // Assert
        IndexConflictException conflict = (await Assert.That(act).ThrowsExactly<IndexConflictException>())!;
        await Assert.That(conflict.Message).IsEqualTo($"The document ID {Document} already holds other content in this index.");
        byte[] retained = await app.Documents.ReadOriginalAsync(s_workspace, Index, Document, cancellationToken);
        await Assert.That(Convert.ToHexString(retained)).IsEqualTo(Convert.ToHexString(bytes));
        await Assert.That(await CountAsync("IndexDocuments", cancellationToken)).IsEqualTo(1);
    }

    [Test]
    public async Task AdmitDocument_FilenameTakenInTheFolder_IsAConflictThatNamesTheFilename(CancellationToken cancellationToken)
    {
        // Arrange
        (IndexTestApplication app, _) = await PrepareAsync(cancellationToken);
        await app.Documents.AdmitDocumentAsync(Command(Encoding.UTF8.GetBytes(Passage)), cancellationToken);

        // Act: another document, whose filename differs in case only.
        Func<Task> act = () => app.Documents.AdmitDocumentAsync(
            Command(Encoding.UTF8.GetBytes("Other content.")) with { DocumentId = OtherDocument, FileName = "EVIDENCE.md" }, cancellationToken);

        // Assert
        IndexConflictException conflict = (await Assert.That(act).ThrowsExactly<IndexConflictException>())!;
        await Assert.That(conflict.Message).IsEqualTo("A document with that filename already exists in this folder.");
        IndexDocument retained = await Assert.That((await app.Catalogs.SourcesAsync(s_workspace, Index, cancellationToken)).Documents).HasSingleItem();
        await Assert.That(retained.Id).IsEqualTo(Document);
        await Assert.That(await CountAsync("IndexDocumentPayloads", cancellationToken)).IsEqualTo(1);
    }

    [Test]
    public async Task AdmitDocument_SameFilenameInAnotherFolder_IsAdmitted(CancellationToken cancellationToken)
    {
        // Arrange
        (IndexTestApplication app, _) = await PrepareAsync(cancellationToken);
        Guid archive = (await app.Catalogs.CreateFolderAsync(s_workspace, Index, "Archive", cancellationToken)).Id;
        await app.Documents.AdmitDocumentAsync(Command(Encoding.UTF8.GetBytes(Passage)), cancellationToken);

        // Act
        AdmitDocumentResult actual = await app.Documents.AdmitDocumentAsync(
            Command(Encoding.UTF8.GetBytes("Other content.")) with { DocumentId = OtherDocument, Folder = "Archive" }, cancellationToken);

        // Assert
        await Assert.That(actual.Created).IsTrue();
        await Assert.That(actual.Document.FolderId).IsEqualTo(archive);
        await Assert.That((await app.Catalogs.SourcesAsync(s_workspace, Index, cancellationToken)).Documents.Count).IsEqualTo(2);
    }

    /// <summary>
    /// The folder is named, and a name is found as the store compares names: without regard to case.
    /// </summary>
    /// <param name="cancellationToken">Cancels the calls when the test run stops.</param>
    [Test]
    public async Task AdmitDocument_FolderNamedInAnotherCase_FindsTheFolderOfThisStore(CancellationToken cancellationToken)
    {
        // Arrange
        (IndexTestApplication app, Guid folder) = await PrepareAsync(cancellationToken);

        // Act
        AdmitDocumentResult actual = await app.Documents.AdmitDocumentAsync(
            Command(Encoding.UTF8.GetBytes(Passage)) with { Folder = " sOURCES " }, cancellationToken);

        // Assert
        await Assert.That(actual.Created).IsTrue();
        await Assert.That(actual.Document.FolderId).IsEqualTo(folder);
    }

    [Test]
    public async Task AdmitDocument_FolderTheIndexDoesNotHold_IsNotFound(CancellationToken cancellationToken)
    {
        // Arrange
        (IndexTestApplication app, _) = await PrepareAsync(cancellationToken);

        // Act
        Func<Task> act = () => app.Documents.AdmitDocumentAsync(
            Command(Encoding.UTF8.GetBytes(Passage)) with { Folder = "Elsewhere" }, cancellationToken);

        // Assert
        IndexNotFoundException missing = (await Assert.That(act).ThrowsExactly<IndexNotFoundException>())!;
        await Assert.That(missing.Message).IsEqualTo("This index has no folder with that name.");
        await Assert.That(await CountAsync("IndexDocuments", cancellationToken)).IsEqualTo(0);
        // An admission makes no folder: only the folder of the setup is there.
        await Assert.That(await CountAsync("IndexFolders", cancellationToken)).IsEqualTo(1);
    }

    [Test]
    public async Task AdmitDocument_IndexTheWorkspaceDoesNotHold_IsNotFound(CancellationToken cancellationToken)
    {
        // Arrange
        (IndexTestApplication app, _) = await PrepareAsync(cancellationToken);

        // Act
        Func<Task> act = () => app.Documents.AdmitDocumentAsync(
            Command(Encoding.UTF8.GetBytes(Passage)) with { Destination = new(s_workspace, "absent") }, cancellationToken);

        // Assert
        IndexNotFoundException missing = (await Assert.That(act).ThrowsExactly<IndexNotFoundException>())!;
        await Assert.That(missing.Message).IsEqualTo("Choose an index in this workspace.");
        await Assert.That(await CountAsync("IndexDocuments", cancellationToken)).IsEqualTo(0);
    }

    [Test]
    [Arguments("")]
    [Arguments("7k3m9q2")]
    [Arguments("7k3m9q2de")]
    [Arguments("7K3M9Q2D")]
    [Arguments("7k3m9q2i")]
    [Arguments("7k3m 9q2")]
    public async Task AdmitDocument_IdOfTheWrongForm_IsRefusedAsARule(string documentId, CancellationToken cancellationToken)
    {
        // Arrange
        (IndexTestApplication app, _) = await PrepareAsync(cancellationToken);

        // Act
        Func<Task> act = () => app.Documents.AdmitDocumentAsync(
            Command(Encoding.UTF8.GetBytes(Passage)) with { DocumentId = documentId }, cancellationToken);

        // Assert
        await Assert.That(act).ThrowsExactly<IndexRuleException>();
        await Assert.That(await CountAsync("IndexDocuments", cancellationToken)).IsEqualTo(0);
    }

    /// <summary>
    /// A workspace outside the operator's limit is reported as an unknown one, so the failure does not confirm that it exists.
    /// </summary>
    /// <param name="cancellationToken">Cancels the calls when the test run stops.</param>
    [Test]
    public async Task AdmitDocument_WorkspaceOutsideTheOperatorsLimit_IsReportedAsNotFound(CancellationToken cancellationToken)
    {
        // Arrange: the index and its folder exist, and this host may serve another workspace only.
        await PrepareAsync(cancellationToken);
        var permitted = Guid.NewGuid();
        await using (EpicDbContext db = EpicDbContextFactory.Create(Database))
        {
            db.InsertWorkspace(permitted.ToString("D"), WorkspaceCatalogScope.OrganizationId.ToString("D"), "permitted", "Permitted");
        }

        var limited = new IndexTestApplication(new IndexTestStore(Database,
            new SqliteWorkspaceCatalogQueryService(Database, WorkspaceAccess.Only(permitted))));
        AdmitDocumentCommand command = Command(Encoding.UTF8.GetBytes(Passage));

        // Act
        Func<Task> outside = () => limited.Documents.AdmitDocumentAsync(command, cancellationToken);
        Func<Task> unknown = () => limited.Documents.AdmitDocumentAsync(
            command with { Destination = new(Guid.NewGuid(), Index) }, cancellationToken);

        // Assert
        IndexNotFoundException hidden = (await Assert.That(outside).ThrowsExactly<IndexNotFoundException>())!;
        IndexNotFoundException absent = (await Assert.That(unknown).ThrowsExactly<IndexNotFoundException>())!;
        await Assert.That(hidden.Message).IsEqualTo(absent.Message);
        await Assert.That(await CountAsync("IndexDocuments", cancellationToken)).IsEqualTo(0);
    }

    [Test]
    public async Task AdmitDocument_AdmittedDocument_IsNamedAsASourceAndCitedByADossier(CancellationToken cancellationToken)
    {
        // Arrange
        (IndexTestApplication app, _) = await PrepareAsync(cancellationToken);
        const string text = "Before. " + Passage + " After.";
        await app.Documents.AdmitDocumentAsync(Command(WithByteOrderMark(text)), cancellationToken);

        // Act
        DossierEntry saved = await app.Dossiers.SaveDossierAsync(s_workspace, Index, DraftThatCites(Passage), cancellationToken);

        // Assert
        DossierRead read = await app.Dossiers.ReadDossierAsync(s_workspace, Index, saved.Id, null, cancellationToken);
        DossierSource source = await Assert.That(read.Sources).HasSingleItem();
        await Assert.That(source.Id).IsEqualTo(Document);
        await Assert.That(await app.Dossiers.ReadDossierSourceAsync(s_workspace, Index, saved.Id, saved.RevisionId, Document, cancellationToken))
            .IsEqualTo(text);
        // The citation is checked against the admitted text: a passage that is not in it is refused.
        await Assert.That(() => app.Dossiers.SaveDossierAsync(s_workspace, Index, DraftThatCites("A passage the document does not hold."), cancellationToken))
            .ThrowsExactly<IndexRuleException>();
    }

    /// <summary>
    /// Two callers that admit the same document at the same moment store it once: one stores it, the other finds it.
    /// </summary>
    /// <param name="cancellationToken">Cancels the calls when the test run stops.</param>
    [Test]
    public async Task AdmitDocument_TwoCallersAtTheSameMoment_StoreTheDocumentOnce(CancellationToken cancellationToken)
    {
        // Arrange
        (IndexTestApplication app, _) = await PrepareAsync(cancellationToken);
        AdmitDocumentCommand command = Command(Encoding.UTF8.GetBytes(Passage));
        var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Task<AdmitDocumentResult>[] admissions = [.. Enumerable.Range(0, 2).Select(_ => Task.Run(async () =>
        {
            await start.Task;
            return await app.Documents.AdmitDocumentAsync(command, cancellationToken);
        }, cancellationToken))];

        // Act
        start.SetResult();
        AdmitDocumentResult[] actual = await Task.WhenAll(admissions);

        // Assert
        await Assert.That(actual.Count(result => result.Created)).IsEqualTo(1);
        await Assert.That(actual[0].Document).IsEqualTo(actual[1].Document);
        await Assert.That(await CountAsync("IndexDocuments", cancellationToken)).IsEqualTo(1);
        await Assert.That(await CountAsync("IndexDocumentPayloads", cancellationToken)).IsEqualTo(1);
    }

    /// <summary>
    /// A commit whose acknowledgement was lost is reported as unknown with the ID to send again, and the repeat finds the document.
    /// </summary>
    /// <param name="cancellationToken">Cancels the calls when the test run stops.</param>
    [Test]
    public async Task AdmitDocument_CommitThatCouldNotBeConfirmed_IsAnsweredAsAlreadyThereWhenSentAgain(CancellationToken cancellationToken)
    {
        // Arrange
        (IndexTestApplication app, _) = await PrepareAsync(cancellationToken);
        AdmitDocumentCommand command = Command(Encoding.UTF8.GetBytes(Passage));
        var acknowledgement = new LostSqliteCommitAcknowledgement();
        var interrupted = new IndexTestApplication(new IndexTestStore(Database, new SqliteWorkspaceCatalogQueryService(Database), acknowledgement));
        acknowledgement.Arm();

        // Act
        Func<Task> act = () => interrupted.Documents.AdmitDocumentAsync(command, cancellationToken);

        // Assert
        IndexCommitUnknownException unknown = (await Assert.That(act).ThrowsExactly<IndexCommitUnknownException>())!;
        await Assert.That(unknown.Message).Contains(Document, StringComparison.Ordinal);
        AdmitDocumentResult repeat = await app.Documents.AdmitDocumentAsync(command, cancellationToken);
        await Assert.That(repeat.Created).IsFalse();
        await Assert.That(await CountAsync("IndexDocuments", cancellationToken)).IsEqualTo(1);
    }

    private static AdmitDocumentCommand Command(byte[] bytes) =>
        new(new(s_workspace, Index), Document, Folder, FileName, null, null, Convert.ToBase64String(bytes));

    // The bytes of a file that an editor saved as UTF-8 with a byte order mark.
    private static byte[] WithByteOrderMark(string text) => [.. Encoding.UTF8.GetPreamble(), .. Encoding.UTF8.GetBytes(text)];

    // One page that embeds one statement, whose source cites a passage of the admitted document.
    private static DossierDraft DraftThatCites(string passage)
    {
        var statement = new DossierStatementDraft(Guid.NewGuid(), Guid.NewGuid(), "Claim",
            [new("Evidence", "https://example.test/evidence", passage, new DateTimeOffset(2026, 1, 4, 0, 0, 0, TimeSpan.Zero), DocumentId: Document)]);
        return new(Guid.NewGuid(), Guid.NewGuid(), null, "Dossier", "Description", "Summary",
            new(Guid.NewGuid(), "Main", "Main body", [new(statement.RevisionId, 4)]), [], [Document], [statement]);
    }

    // A fresh database with the fixture workspace, one index in it and one folder in the index.
    private async Task<(IndexTestApplication Application, Guid Folder)> PrepareAsync(CancellationToken cancellationToken)
    {
        await TestDatabase.CreateAsync(Database, cancellationToken);
        await CatalogSeed.EnsureRepositoryAsync(Database, cancellationToken: cancellationToken);
        var application = new IndexTestApplication(new IndexTestStore(Database, new SqliteWorkspaceCatalogQueryService(Database)));
        await application.Catalogs.CreateIndexAsync(s_workspace, Index, "Research", "", cancellationToken);
        return (application, (await application.Catalogs.CreateFolderAsync(s_workspace, Index, Folder, cancellationToken)).Id);
    }

    private async Task<int> CountAsync(string table, CancellationToken cancellationToken)
    {
        await using EpicDbContext db = EpicDbContextFactory.Create(Database);
        // The table names are the fixed ones of the tests above.
        string query = $"SELECT count(*) AS Value FROM {table}";
        return await db.Database.SqlQueryRaw<int>(query).SingleAsync(cancellationToken);
    }
}
