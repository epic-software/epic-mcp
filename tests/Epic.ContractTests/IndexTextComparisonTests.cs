using System.Linq.Expressions;
using System.Security.Cryptography;
using System.Text;
using Epic.Index;
using Epic.Index.Data.EntityFramework;
using Epic.Index.Data.EntityFramework.Payloads;
using Epic.Index.Data.EntityFramework.Repositories;
using Epic.Index.Data.EntityFramework.Summaries;
using Epic.Index.Domain;
using Epic.Infra.Sqlite;
using Epic.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Query.SqlExpressions;

namespace Epic.ContractTests;

/// <summary>
/// Pins that the repositories of the indexes compare a text a caller gives through <see cref="IndexDataContext.SameText"/>
/// at every call site, on a database that ignores the spaces at the end of a text.
/// </summary>
/// <remarks>
/// The database is SQLite with the collation <c>RTRIM</c> on every text column, and <c>NOCASE</c> on the title of a
/// page revision, because a page title is admitted without spaces at its end. The storage of the test maps
/// <see cref="IndexDataContext.SameText"/> to <c>=</c> under the collation <c>BINARY</c>, so a call site that compares
/// with <c>==</c> instead finds a row that differs from the given text.
/// </remarks>
public sealed class IndexTextComparisonTests : IDisposable
{
    private const string Key = "research";
    private const string KeyWithSpace = "research ";
    private const string FolderName = "Sources";
    private const string FirstFileName = "evidence.md";
    private const string SecondFileName = "appendix.md";
    private const string FirstTitle = "Evidence";
    private const string SecondTitle = "appendix";
    private const string DossierTitle = "Dossier";
    private const string MainTitle = "Main";
    private const string MainBody = "Main body";
    private const string FirstDocument = "a0000001";
    private const string SecondDocument = "b0000002";

    private static readonly Guid s_workspace = new("70000000-0000-0000-0000-000000000001");
    private static readonly Guid s_dossier = new("70000000-0000-0000-0000-000000000002");
    private static readonly Guid s_firstRevision = new("70000000-0000-0000-0000-000000000003");
    private static readonly Guid s_secondRevision = new("70000000-0000-0000-0000-000000000004");
    private static readonly Guid s_mainPage = new("70000000-0000-0000-0000-000000000005");
    private static readonly Guid s_reservation = new("70000000-0000-0000-0000-000000000006");
    private static readonly Guid s_newReservation = new("70000000-0000-0000-0000-000000000007");
    private static readonly DateTimeOffset s_savedAt = new(2026, 12, 14, 9, 0, 0, TimeSpan.Zero);
    private static readonly byte[] s_firstBytes = Encoding.UTF8.GetBytes("# Evidence");
    private static readonly byte[] s_secondBytes = Encoding.UTF8.GetBytes("# Appendix");

    private readonly SqliteConnection _connection = new("Data Source=:memory:");

    /// <summary>
    /// Opens the in-memory database of the test and creates its tables.
    /// </summary>
    public IndexTextComparisonTests()
    {
        _connection.Open();
        using TrailingSpaceContext db = Open();
        db.Database.EnsureCreated();
    }

    /// <summary>
    /// Closes the in-memory database, which removes it.
    /// </summary>
    public void Dispose() => _connection.Dispose();

    [Test]
    [EpicRequirement("index-module")]
    public async Task PlainEquals_KeyWithSpaceAtTheEnd_FindsTheIndexStoredWithoutIt()
    {
        // Arrange
        await ArrangeAsync();

        // Act
        var count = await CountAsync("SELECT COUNT(*) FROM Indexes WHERE IndexKey = 'research '");

        // Assert
        await Assert.That(count).IsEqualTo(1L);
    }

    [Test]
    [EpicRequirement("index-module")]
    public async Task EqualsUnderBinaryCollation_KeyWithSpaceAtTheEnd_FindsNoIndex()
    {
        // Arrange
        await ArrangeAsync();

        // Act
        var count = await CountAsync("SELECT COUNT(*) FROM Indexes WHERE IndexKey = 'research ' COLLATE BINARY");

        // Assert
        await Assert.That(count).IsEqualTo(0L);
    }

    [Test]
    [EpicRequirement("index-module")]
    public async Task PlainEquals_PageTitleInOtherCase_FindsThePageRevision()
    {
        // Arrange
        await ArrangeAsync();

        // Act
        var count = await CountAsync("SELECT COUNT(*) FROM IndexRecordingRevisions WHERE Title = 'MAIN'");

        // Assert
        await Assert.That(count).IsEqualTo(1L);
    }

    [Test]
    [EpicRequirement("index-module")]
    [Arguments("IndexFolders", "NameKey", "SOURCES ")]
    [Arguments("IndexDocuments", "FileNameKey", "EVIDENCE.MD ")]
    [Arguments("IndexRecordingRevisions", "Markdown", "Main body ")]
    public async Task PlainEquals_ComparedColumnValueWithSpaceAtTheEnd_FindsTheRowStoredWithoutIt(string table, string column, string value)
    {
        // Arrange
        await ArrangeAsync();

        // Act
        var count = await CountAsync($"SELECT COUNT(*) FROM {table} WHERE {column} = '{value}'");

        // Assert
        await Assert.That(count).IsEqualTo(1L);
    }

    [Test]
    [EpicRequirement("index-domain")]
    public async Task IndexesFindAsync_KeyWithSpaceAtTheEnd_FindsNoIndex()
    {
        // Arrange
        await ArrangeAsync();
        using TrailingSpaceContext db = Open();

        // Act
        IndexEntry? entry = await new IndexSession(db, s_workspace, null).Indexes.FindAsync(KeyWithSpace, CancellationToken.None);

        // Assert
        await Assert.That(entry).IsNull();
    }

    [Test]
    [EpicRequirement("index-domain")]
    public async Task IndexesFind_KeyWithSpaceAtTheEnd_FindsNoIndex()
    {
        // Arrange
        await ArrangeAsync();
        using TrailingSpaceContext db = Open();

        // Act
        IndexEntry? entry = new IndexRepository(db, s_workspace).Find(KeyWithSpace);

        // Assert
        await Assert.That(entry).IsNull();
    }

    [Test]
    [EpicRequirement("index-domain")]
    public async Task IndexesFindAsync_ExactKey_FindsTheIndex()
    {
        // Arrange
        await ArrangeAsync();
        using TrailingSpaceContext db = Open();

        // Act
        IndexEntry? entry = await new IndexSession(db, s_workspace, null).Indexes.FindAsync(Key, CancellationToken.None);

        // Assert
        await Assert.That(entry).IsEqualTo(new IndexEntry(s_workspace, Key, "Research", ""));
    }

    [Test]
    [EpicRequirement("index-domain")]
    public async Task FoldersExistsAsync_KeyWithSpaceAtTheEnd_ReturnsFalse()
    {
        // Arrange
        Guid folder = await ArrangeAsync();
        using TrailingSpaceContext db = Open();

        // Act
        var exists = await new IndexSession(db, s_workspace, null).Folders.ExistsAsync(KeyWithSpace, folder, CancellationToken.None);

        // Assert
        await Assert.That(exists).IsFalse();
    }

    [Test]
    [EpicRequirement("index-domain")]
    public async Task FoldersExists_KeyWithSpaceAtTheEnd_ReturnsFalse()
    {
        // Arrange
        Guid folder = await ArrangeAsync();
        using TrailingSpaceContext db = Open();

        // Act
        var exists = new FolderRepository(db, s_workspace).Exists(KeyWithSpace, folder);

        // Assert
        await Assert.That(exists).IsFalse();
    }

    [Test]
    [EpicRequirement("index-domain")]
    public async Task FoldersExistsAsync_ExactKey_ReturnsTrue()
    {
        // Arrange
        Guid folder = await ArrangeAsync();
        using TrailingSpaceContext db = Open();

        // Act
        var exists = await new IndexSession(db, s_workspace, null).Folders.ExistsAsync(Key, folder, CancellationToken.None);

        // Assert
        await Assert.That(exists).IsTrue();
    }

    [Test]
    [EpicRequirement("index-domain")]
    public async Task FoldersExists_ExactKey_ReturnsTrue()
    {
        // Arrange
        Guid folder = await ArrangeAsync();
        using TrailingSpaceContext db = Open();

        // Act
        var exists = new FolderRepository(db, s_workspace).Exists(Key, folder);

        // Assert
        await Assert.That(exists).IsTrue();
    }

    [Test]
    [EpicRequirement("index-domain")]
    public async Task FoldersFindAsync_KeyWithSpaceAtTheEnd_FindsNoFolder()
    {
        // Arrange
        await ArrangeAsync();
        using TrailingSpaceContext db = Open();

        // Act
        Guid? found = await new IndexSession(db, s_workspace, null).Folders.FindAsync(KeyWithSpace, FolderName, CancellationToken.None);

        // Assert
        await Assert.That(found).IsNull();
    }

    [Test]
    [EpicRequirement("index-domain")]
    public async Task FoldersFind_KeyWithSpaceAtTheEnd_FindsNoFolder()
    {
        // Arrange
        await ArrangeAsync();
        using TrailingSpaceContext db = Open();

        // Act
        Guid? found = new FolderRepository(db, s_workspace).Find(KeyWithSpace, FolderName);

        // Assert
        await Assert.That(found).IsNull();
    }

    [Test]
    [EpicRequirement("index-domain")]
    public async Task FoldersFindAsync_NameWithSpaceAtTheEnd_FindsNoFolder()
    {
        // Arrange
        await ArrangeAsync();
        using TrailingSpaceContext db = Open();

        // Act
        Guid? found = await new IndexSession(db, s_workspace, null).Folders.FindAsync(Key, FolderName + " ", CancellationToken.None);

        // Assert
        await Assert.That(found).IsNull();
    }

    [Test]
    [EpicRequirement("index-domain")]
    public async Task FoldersFind_NameWithSpaceAtTheEnd_FindsNoFolder()
    {
        // Arrange
        await ArrangeAsync();
        using TrailingSpaceContext db = Open();

        // Act
        Guid? found = new FolderRepository(db, s_workspace).Find(Key, FolderName + " ");

        // Assert
        await Assert.That(found).IsNull();
    }

    [Test]
    [EpicRequirement("index-domain")]
    public async Task FoldersFindAsync_ExactKeyAndName_FindsTheFolder()
    {
        // Arrange
        Guid folder = await ArrangeAsync();
        using TrailingSpaceContext db = Open();

        // Act
        Guid? found = await new IndexSession(db, s_workspace, null).Folders.FindAsync(Key, FolderName, CancellationToken.None);

        // Assert
        await Assert.That(found).IsEqualTo(folder);
    }

    [Test]
    [EpicRequirement("index-domain")]
    public async Task FoldersListAsync_KeyWithSpaceAtTheEnd_ListsNoFolder()
    {
        // Arrange
        await ArrangeAsync();
        using TrailingSpaceContext db = Open();

        // Act
        IReadOnlyList<IndexFolder> folders = await new IndexSession(db, s_workspace, null).Folders.ListAsync(KeyWithSpace, CancellationToken.None);

        // Assert
        await Assert.That(folders).IsEmpty();
    }

    [Test]
    [EpicRequirement("index-domain")]
    public async Task FoldersListAsync_ExactKey_ListsTheFolder()
    {
        // Arrange
        Guid folder = await ArrangeAsync();
        using TrailingSpaceContext db = Open();

        // Act
        IReadOnlyList<IndexFolder> folders = await new IndexSession(db, s_workspace, null).Folders.ListAsync(Key, CancellationToken.None);

        // Assert
        await Assert.That(folders).IsEquivalentTo([new IndexFolder(folder, s_workspace, Key, FolderName)], CollectionOrdering.Matching);
    }

    [Test]
    [EpicRequirement("index-domain")]
    public async Task FoldersListAsyncPaged_KeyWithSpaceAtTheEnd_ListsNoFolder()
    {
        // Arrange
        await ArrangeAsync();
        using TrailingSpaceContext db = Open();

        // Act
        IReadOnlyList<IndexFolder> folders = await new IndexSession(db, s_workspace, null).Folders.ListAsync(KeyWithSpace, null, 10,
            CancellationToken.None);

        // Assert
        await Assert.That(folders).IsEmpty();
    }

    [Test]
    [EpicRequirement("index-domain")]
    public async Task FoldersListAsyncPaged_ExactKey_ListsTheFolder()
    {
        // Arrange
        Guid folder = await ArrangeAsync();
        using TrailingSpaceContext db = Open();

        // Act
        IReadOnlyList<IndexFolder> folders = await new IndexSession(db, s_workspace, null).Folders.ListAsync(Key, null, 10,
            CancellationToken.None);

        // Assert
        await Assert.That(folders).IsEquivalentTo([new IndexFolder(folder, s_workspace, Key, FolderName)], CollectionOrdering.Matching);
    }

    [Test]
    [EpicRequirement("index-upload")]
    public async Task DocumentsFindAsync_KeyWithSpaceAtTheEnd_FindsNoDocument()
    {
        // Arrange
        await ArrangeAsync();
        using TrailingSpaceContext db = Open();

        // Act
        RetainedDocument? found = await new IndexSession(db, s_workspace, null).Documents.FindAsync(KeyWithSpace, FirstDocument,
            CancellationToken.None);

        // Assert
        await Assert.That(found).IsNull();
    }

    [Test]
    [EpicRequirement("index-upload")]
    public async Task DocumentsFind_KeyWithSpaceAtTheEnd_FindsNoDocument()
    {
        // Arrange
        await ArrangeAsync();
        using TrailingSpaceContext db = Open();

        // Act
        RetainedDocument? found = new DocumentRepository(db, s_workspace, null).Find(KeyWithSpace, FirstDocument);

        // Assert
        await Assert.That(found).IsNull();
    }

    [Test]
    [EpicRequirement("index-upload")]
    public async Task DocumentsFindAsync_ExactKey_FindsTheDocument()
    {
        // Arrange
        Guid folder = await ArrangeAsync();
        using TrailingSpaceContext db = Open();

        // Act
        RetainedDocument? found = await new IndexSession(db, s_workspace, null).Documents.FindAsync(Key, FirstDocument,
            CancellationToken.None);

        // Assert
        await Assert.That(found).IsEqualTo(new RetainedDocument(
            new IndexDocument(FirstDocument, folder, FirstTitle, "", s_firstBytes.Length, FirstFileName), Digest(s_firstBytes)));
    }

    [Test]
    [EpicRequirement("index-upload")]
    public async Task DocumentsListAsync_KeyWithSpaceAtTheEnd_ListsNoDocument()
    {
        // Arrange
        await ArrangeAsync();
        using TrailingSpaceContext db = Open();

        // Act
        IReadOnlyList<IndexDocument> documents = await new IndexSession(db, s_workspace, null).Documents.ListAsync(KeyWithSpace,
            CancellationToken.None);

        // Assert
        await Assert.That(documents).IsEmpty();
    }

    [Test]
    [EpicRequirement("index-upload")]
    public async Task DocumentsListAsync_ExactKey_ListsBothDocumentsInTitleOrder()
    {
        // Arrange
        Guid folder = await ArrangeAsync();
        using TrailingSpaceContext db = Open();

        // Act
        IReadOnlyList<IndexDocument> documents = await new IndexSession(db, s_workspace, null).Documents.ListAsync(Key,
            CancellationToken.None);

        // Assert
        await Assert.That(documents).IsEquivalentTo([
            new IndexDocument(FirstDocument, folder, FirstTitle, "", s_firstBytes.Length, FirstFileName),
            new IndexDocument(SecondDocument, folder, SecondTitle, "", s_secondBytes.Length, SecondFileName),
        ], CollectionOrdering.Matching);
    }

    [Test]
    [EpicRequirement("index-upload")]
    public async Task DocumentsListAsyncPaged_KeyWithSpaceAtTheEnd_ListsNoDocument()
    {
        // Arrange
        await ArrangeAsync();
        using TrailingSpaceContext db = Open();

        // Act
        IReadOnlyList<IndexDocument> documents = await new IndexSession(db, s_workspace, null).Documents.ListAsync(KeyWithSpace, null, 10,
            CancellationToken.None);

        // Assert
        await Assert.That(documents).IsEmpty();
    }

    [Test]
    [EpicRequirement("index-upload")]
    public async Task DocumentsListAsyncPaged_ExactKey_ListsBothDocuments()
    {
        // Arrange
        Guid folder = await ArrangeAsync();
        using TrailingSpaceContext db = Open();

        // Act
        IReadOnlyList<IndexDocument> documents = await new IndexSession(db, s_workspace, null).Documents.ListAsync(Key, null, 10,
            CancellationToken.None);

        // Assert
        await Assert.That(documents).IsEquivalentTo([
            new IndexDocument(FirstDocument, folder, FirstTitle, "", s_firstBytes.Length, FirstFileName),
            new IndexDocument(SecondDocument, folder, SecondTitle, "", s_secondBytes.Length, SecondFileName),
        ], CollectionOrdering.Matching);
    }

    [Test]
    [EpicRequirement("index-dossier-revisions")]
    public async Task DocumentsForDossierAsync_KeyWithSpaceAtTheEnd_FindsNoSource()
    {
        // Arrange
        await ArrangeAsync();
        using TrailingSpaceContext db = Open();

        // Act
        DossierSource[] sources = await new IndexSession(db, s_workspace, null).Documents.ForDossierAsync(KeyWithSpace, [FirstDocument],
            CancellationToken.None);

        // Assert
        await Assert.That(sources).IsEmpty();
    }

    [Test]
    [EpicRequirement("index-dossier-revisions")]
    public async Task DocumentsForDossierAsync_ExactKey_FindsTheSource()
    {
        // Arrange
        await ArrangeAsync();
        using TrailingSpaceContext db = Open();

        // Act
        DossierSource[] sources = await new IndexSession(db, s_workspace, null).Documents.ForDossierAsync(Key, [FirstDocument],
            CancellationToken.None);

        // Assert
        await Assert.That(sources).IsEquivalentTo([new DossierSource(FirstDocument, FirstFileName, s_firstBytes.Length, Digest(s_firstBytes))],
            CollectionOrdering.Matching);
    }

    [Test]
    [EpicRequirement("index-upload")]
    public async Task DocumentsIsFileNameTakenAsync_FileNameWithSpaceAtTheEnd_ReturnsFalse()
    {
        // Arrange
        Guid folder = await ArrangeAsync();
        using TrailingSpaceContext db = Open();

        // Act
        var taken = await new IndexSession(db, s_workspace, null).Documents.IsFileNameTakenAsync(folder, FirstFileName + " ",
            CancellationToken.None);

        // Assert
        await Assert.That(taken).IsFalse();
    }

    [Test]
    [EpicRequirement("index-upload")]
    public async Task DocumentsIsFileNameTaken_FileNameWithSpaceAtTheEnd_ReturnsFalse()
    {
        // Arrange
        Guid folder = await ArrangeAsync();
        using TrailingSpaceContext db = Open();

        // Act
        var taken = new DocumentRepository(db, s_workspace, null).IsFileNameTaken(folder, FirstFileName + " ");

        // Assert
        await Assert.That(taken).IsFalse();
    }

    [Test]
    [EpicRequirement("index-upload")]
    public async Task DocumentsIsFileNameTakenAsync_ExactFileName_ReturnsTrue()
    {
        // Arrange
        Guid folder = await ArrangeAsync();
        using TrailingSpaceContext db = Open();

        // Act
        var taken = await new IndexSession(db, s_workspace, null).Documents.IsFileNameTakenAsync(folder, FirstFileName,
            CancellationToken.None);

        // Assert
        await Assert.That(taken).IsTrue();
    }

    [Test]
    [EpicRequirement("index-upload")]
    public async Task DocumentsIsFileNameTaken_ExactFileName_ReturnsTrue()
    {
        // Arrange
        Guid folder = await ArrangeAsync();
        using TrailingSpaceContext db = Open();

        // Act
        var taken = new DocumentRepository(db, s_workspace, null).IsFileNameTaken(folder, FirstFileName);

        // Assert
        await Assert.That(taken).IsTrue();
    }

    [Test]
    [EpicRequirement("index-dossier-revisions")]
    public async Task DossiersListHeadsAsync_KeyWithSpaceAtTheEnd_ListsNoDossier()
    {
        // Arrange
        await ArrangeAsync();
        using TrailingSpaceContext db = Open();

        // Act
        IReadOnlyList<DossierEntry> heads = await new IndexSession(db, s_workspace, null).Dossiers.ListHeadsAsync(KeyWithSpace,
            CancellationToken.None);

        // Assert
        await Assert.That(heads).IsEmpty();
    }

    [Test]
    [EpicRequirement("index-dossier-revisions")]
    public async Task DossiersListHeadsAsync_ExactKey_ListsTheDossier()
    {
        // Arrange
        await ArrangeAsync();
        using TrailingSpaceContext db = Open();

        // Act
        IReadOnlyList<DossierEntry> heads = await new IndexSession(db, s_workspace, null).Dossiers.ListHeadsAsync(Key,
            CancellationToken.None);

        // Assert
        await Assert.That(heads).IsEquivalentTo([new DossierEntry(s_dossier, s_firstRevision, DossierTitle, "")], CollectionOrdering.Matching);
    }

    [Test]
    [EpicRequirement("index-dossier-revisions")]
    public async Task DossiersRetainedAsync_OnlyTheExactIndexKeyMatches()
    {
        // Arrange
        await ArrangeAsync();
        using TrailingSpaceContext db = Open();
        var session = new IndexSession(db, s_workspace, null);
        var version = new DossierVersion(s_dossier, s_firstRevision);

        // Act
        IReadOnlySet<DossierVersion> exact = await session.Dossiers.RetainedAsync(Key, [version], CancellationToken.None);
        IReadOnlySet<DossierVersion> padded = await session.Dossiers.RetainedAsync(KeyWithSpace, [version], CancellationToken.None);

        // Assert
        await Assert.That(exact).IsEquivalentTo([version]);
        await Assert.That(padded).IsEmpty();
    }

    [Test]
    [EpicRequirement("index-dossier-revisions")]
    public async Task DossiersListHeadsAsyncPaged_KeyWithSpaceAtTheEnd_ListsNoDossier()
    {
        // Arrange
        await ArrangeAsync();
        using TrailingSpaceContext db = Open();

        // Act
        IReadOnlyList<DossierEntry> heads = await new IndexSession(db, s_workspace, null).Dossiers.ListHeadsAsync(KeyWithSpace, null, 10,
            CancellationToken.None);

        // Assert
        await Assert.That(heads).IsEmpty();
    }

    [Test]
    [EpicRequirement("index-dossier-revisions")]
    public async Task DossiersListHeadsAsyncPaged_ExactKey_ListsTheDossier()
    {
        // Arrange
        await ArrangeAsync();
        using TrailingSpaceContext db = Open();

        // Act
        IReadOnlyList<DossierEntry> heads = await new IndexSession(db, s_workspace, null).Dossiers.ListHeadsAsync(Key, null, 10,
            CancellationToken.None);

        // Assert
        await Assert.That(heads).IsEquivalentTo([new DossierEntry(s_dossier, s_firstRevision, DossierTitle, "")], CollectionOrdering.Matching);
    }

    [Test]
    [EpicRequirement("index-dossier-revisions")]
    public async Task DossiersFindAsync_KeyWithSpaceAtTheEnd_FindsNoDossier()
    {
        // Arrange
        await ArrangeAsync();
        using TrailingSpaceContext db = Open();

        // Act
        ISavedDossier? saved = await new IndexSession(db, s_workspace, null).Dossiers.FindAsync(KeyWithSpace, s_dossier, null,
            CancellationToken.None);

        // Assert
        await Assert.That(saved).IsNull();
    }

    [Test]
    [EpicRequirement("index-dossier-revisions")]
    public async Task DossiersFindUnchangedPagesAsync_MarkdownWithSpaceAtTheEnd_FindsNoPageRevision()
    {
        // Arrange
        await ArrangeAsync();
        using TrailingSpaceContext db = Open();
        IDossierRepository dossiers = new IndexSession(db, s_workspace, null).Dossiers;
        ISavedDossier head = (await dossiers.FindAsync(Key, s_dossier, null, CancellationToken.None))!;

        // Act
        IReadOnlyDictionary<Guid, Guid> unchanged = await dossiers.FindUnchangedPagesAsync(head, [new DossierPage(s_mainPage, MainTitle, MainBody + " ")],
            CancellationToken.None);

        // Assert
        await Assert.That(unchanged).IsEmpty();
    }

    [Test]
    [EpicRequirement("index-dossier-revisions")]
    public async Task DossiersFindUnchangedPagesAsync_TitleInOtherCase_FindsNoPageRevision()
    {
        // Arrange
        await ArrangeAsync();
        using TrailingSpaceContext db = Open();
        IDossierRepository dossiers = new IndexSession(db, s_workspace, null).Dossiers;
        ISavedDossier head = (await dossiers.FindAsync(Key, s_dossier, null, CancellationToken.None))!;

        // Act
        IReadOnlyDictionary<Guid, Guid> unchanged = await dossiers.FindUnchangedPagesAsync(head, [new DossierPage(s_mainPage, MainTitle.ToUpperInvariant(), MainBody)],
            CancellationToken.None);

        // Assert
        await Assert.That(unchanged).IsEmpty();
    }

    [Test]
    [EpicRequirement("index-dossier-revisions")]
    public async Task DossiersFindUnchangedPagesAsync_ExactTitleAndMarkdown_FindsTheMainPageRevision()
    {
        // Arrange
        await ArrangeAsync();
        using TrailingSpaceContext db = Open();
        IDossierRepository dossiers = new IndexSession(db, s_workspace, null).Dossiers;
        ISavedDossier head = (await dossiers.FindAsync(Key, s_dossier, null, CancellationToken.None))!;
        DossierPageSnapshot main = await head.MainPageAsync(CancellationToken.None);

        // Act
        IReadOnlyDictionary<Guid, Guid> unchanged = await dossiers.FindUnchangedPagesAsync(head, [new DossierPage(s_mainPage, MainTitle, MainBody)],
            CancellationToken.None);

        // Assert
        await Assert.That(unchanged[s_mainPage]).IsEqualTo(main.RevisionId);
    }

    [Test]
    [EpicRequirement("index-dossier-revisions")]
    public async Task SavedDossierSourcesAsync_SourceStoredUnderKeyWithSpaceAtTheEnd_ListsOnlyTheSourceUnderTheExactKey()
    {
        // Arrange
        await ArrangeAsync();
        await ArrangeSuccessorUnderKeyWithSpaceAsync();
        using TrailingSpaceContext db = Open();
        ISavedDossier head = (await new IndexSession(db, s_workspace, null).Dossiers.FindAsync(Key, s_dossier, null,
            CancellationToken.None))!;

        // Act
        DossierSource[] sources = await head.SourcesAsync(CancellationToken.None);

        // Assert
        await Assert.That(sources).IsEquivalentTo([new DossierSource(FirstDocument, FirstFileName, s_firstBytes.Length, Digest(s_firstBytes))]);
    }

    [Test]
    [EpicRequirement("index-dossier-revisions")]
    public async Task SavedDossierAttachesAsync_SourceStoredUnderKeyWithSpaceAtTheEnd_ReturnsFalse()
    {
        // Arrange
        await ArrangeAsync();
        await ArrangeSuccessorUnderKeyWithSpaceAsync();
        using TrailingSpaceContext db = Open();
        ISavedDossier head = (await new IndexSession(db, s_workspace, null).Dossiers.FindAsync(Key, s_dossier, null,
            CancellationToken.None))!;

        // Act
        var attaches = await head.AttachesAsync(new DocumentId(SecondDocument), CancellationToken.None);

        // Assert
        await Assert.That(attaches).IsFalse();
    }

    [Test]
    [EpicRequirement("index-dossier-revisions")]
    public async Task SavedDossierHistoryAsync_SourceStoredUnderKeyWithSpaceAtTheEnd_ShowsOnlyTheSourcesUnderTheExactKey()
    {
        // Arrange
        await ArrangeAsync();
        await ArrangeSuccessorUnderKeyWithSpaceAsync();
        using TrailingSpaceContext db = Open();
        ISavedDossier head = (await new IndexSession(db, s_workspace, null).Dossiers.FindAsync(Key, s_dossier, null,
            CancellationToken.None))!;

        // Act
        DossierActivitySnapshot[] history = await head.HistoryAsync(null, 10, CancellationToken.None);

        // Assert
        await Assert.That(history.Select(activity => activity.RevisionId)).IsEquivalentTo([s_secondRevision, s_firstRevision],
            CollectionOrdering.Matching);
        await Assert.That(history[0].Sources).IsEquivalentTo([new DossierActivitySource(FirstDocument, FirstFileName)],
            CollectionOrdering.Matching);
        await Assert.That(history[1].Sources).IsEquivalentTo([new DossierActivitySource(FirstDocument, FirstFileName)],
            CollectionOrdering.Matching);
    }

    [Test]
    [EpicRequirement("index-upload")]
    public async Task DocumentPayloadTableFindAsync_KeyWithSpaceAtTheEnd_FindsNoBytes()
    {
        // Arrange
        await ArrangeAsync();
        using TrailingSpaceContext db = Open();

        // Act
        byte[]? bytes = await DocumentPayloadTable.FindAsync(db, s_workspace, KeyWithSpace, FirstDocument, CancellationToken.None);

        // Assert
        await Assert.That(bytes).IsNull();
    }

    [Test]
    [EpicRequirement("index-upload")]
    public async Task DocumentPayloadTableFindAsync_ExactKey_FindsTheBytes()
    {
        // Arrange
        await ArrangeAsync();
        using TrailingSpaceContext db = Open();

        // Act
        byte[]? bytes = await DocumentPayloadTable.FindAsync(db, s_workspace, Key, FirstDocument, CancellationToken.None);

        // Assert
        await Assert.That(bytes).IsEquivalentTo(s_firstBytes);
    }

    [Test]
    [EpicRequirement("index-module")]
    public async Task SummaryRequestStoreReserve_KeyWithSpaceAtTheEnd_LeavesTheReservationUnderTheExactKey()
    {
        // Arrange
        await ArrangeAsync();
        using TrailingSpaceContext db = Open();
        var store = new SummaryRequestStore(db);

        // Act
        store.Reserve(s_workspace, KeyWithSpace, FirstDocument, new IndexSummaryReservation(s_newReservation, true));

        // Assert
        await Assert.That(store.Find(s_reservation))
            .IsEqualTo(new SummaryRequest(s_workspace, Key, FirstDocument, false, false, FirstTitle, ""));
    }

    [Test]
    [EpicRequirement("index-module")]
    public async Task SummaryRequestStoreApplyToDocument_KeyWithSpaceAtTheEnd_LeavesTheDocumentAsItWas()
    {
        // Arrange
        Guid folder = await ArrangeAsync();
        using TrailingSpaceContext db = Open();
        // The store returns the stored key from Find, so no caller gives a request with a space at the end of its key;
        // only such a request reaches the comparison of the key with one that differs from the stored one.
        var request = new SummaryRequest(s_workspace, KeyWithSpace, FirstDocument, true, false, FirstTitle, "");

        // Act
        new SummaryRequestStore(db).ApplyToDocument(request, "Summarized", "Summary of the evidence");

        // Assert
        RetainedDocument? document = new DocumentRepository(db, s_workspace, null).Find(Key, FirstDocument);
        await Assert.That(document).IsEqualTo(new RetainedDocument(
            new IndexDocument(FirstDocument, folder, FirstTitle, "", s_firstBytes.Length, FirstFileName), Digest(s_firstBytes)));
    }

    [Test]
    [EpicRequirement("index-module")]
    public async Task SummaryRequestStoreApplyToDocument_ExactKey_ReplacesTheTitleAndTheDescription()
    {
        // Arrange
        Guid folder = await ArrangeAsync();
        using TrailingSpaceContext db = Open();
        var request = new SummaryRequest(s_workspace, Key, FirstDocument, true, false, FirstTitle, "");

        // Act
        new SummaryRequestStore(db).ApplyToDocument(request, "Summarized", "Summary of the evidence");

        // Assert
        RetainedDocument? document = new DocumentRepository(db, s_workspace, null).Find(Key, FirstDocument);
        await Assert.That(document).IsEqualTo(new RetainedDocument(
            new IndexDocument(FirstDocument, folder, "Summarized", "Summary of the evidence", s_firstBytes.Length, FirstFileName),
            Digest(s_firstBytes)));
    }

    private static string Digest(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes));

    private TrailingSpaceContext Open() => new(_connection);

    private async Task<long> CountAsync(string sql)
    {
        await using SqliteCommand command = _connection.CreateCommand();
        command.CommandText = sql;
        return (long)(await command.ExecuteScalarAsync())!;
    }

    // One index with a folder, two documents, a dossier whose first revision attaches the first document, and a
    // reservation of a summary of the first document. Returns the identity of the folder.
    private async Task<Guid> ArrangeAsync()
    {
        using TrailingSpaceContext db = Open();
        var session = new IndexSession(db, s_workspace, null);
        var folder = Folder.Admit(FolderName);
        var mainPage = new DossierPage(s_mainPage, MainTitle, MainBody);
        DossierRevision revision = Dossier.Create(s_dossier, DossierTitle, "", "Summary")
            .Compose(s_firstRevision, null, mainPage, [], [new DocumentId(FirstDocument)], [], s_savedAt);
        session.Indexes.Add(KnowledgeIndex.Create(s_workspace, Key, "Research", ""));
        session.Folders.Add(Key, folder);
        session.Documents.Add(Key, folder.Id, MarkdownDocument.Admit(new DocumentId(FirstDocument), FirstFileName, s_firstBytes.Length,
            FirstTitle), Digest(s_firstBytes), s_firstBytes);
        session.Documents.Add(Key, folder.Id, MarkdownDocument.Admit(new DocumentId(SecondDocument), SecondFileName, s_secondBytes.Length),
            Digest(s_secondBytes), s_secondBytes);
        session.Dossiers.Add(Key, new DossierRevisionPlan(revision, null, "first", [], new DossierPagePin(mainPage, true, null), []));
        new SummaryRequestStore(db).Reserve(s_workspace, Key, FirstDocument, new IndexSummaryReservation(s_reservation, false));
        await db.SaveChangesAsync();
        return folder.Id;
    }

    // A second revision of the dossier that attaches the second document under the key with a space at its end. The
    // repositories store the key they are given, and no caller gives one with a space at its end, so only such an
    // arrangement reaches the comparisons of a saved dossier with a key that differs from the stored one.
    private async Task ArrangeSuccessorUnderKeyWithSpaceAsync()
    {
        using TrailingSpaceContext db = Open();
        IDossierRepository dossiers = new IndexSession(db, s_workspace, null).Dossiers;
        ISavedDossier head = (await dossiers.FindAsync(Key, s_dossier, null, CancellationToken.None))!;
        await dossiers.AddSuccessorAsync(KeyWithSpace, head,
            new DossierSuccessor(s_secondRevision, "Summary", "second", s_savedAt, SecondDocument), CancellationToken.None);
        await db.SaveChangesAsync();
    }

    /// <summary>
    /// A storage of the indexes on SQLite that compares text as a database does that ignores the spaces at the end of a
    /// text, with <see cref="IndexDataContext.SameText"/> mapped to a comparison that sees every character.
    /// </summary>
    /// <param name="connection">The open connection of the test, which keeps the in-memory database.</param>
    private sealed class TrailingSpaceContext(SqliteConnection connection) : IndexDataContext(
        new DbContextOptionsBuilder<TrailingSpaceContext>().UseSqlite(connection).Options)
    {
        private const string RecordingRevisionRow = "Epic.Index.Data.EntityFramework.Rows.DossierRecordingRevisionRow";

        /// <inheritdoc/>
        protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
        {
            SqliteStorageConventions.Configure(configurationBuilder);
            configurationBuilder.Properties<string>().UseCollation("RTRIM");
        }

        /// <inheritdoc/>
        protected override void OnConfiguring(DbContextOptionsBuilder optionsBuilder) =>
            optionsBuilder.UseQueryTrackingBehavior(QueryTrackingBehavior.NoTracking);

        /// <inheritdoc/>
        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            IndexStorageModel.Configure(modelBuilder);
            IndexStorageModel.ConfigureDocumentPayloads(modelBuilder);
            IndexStorageModel.ConfigureSummaryRequests(modelBuilder);
            SqliteGuidConverter.KeepSuppliedIdentities(modelBuilder, typeof(IndexStorageModel).Assembly);
            // A page title is admitted without spaces at its end, so only a title column that ignores case shows its comparison.
            modelBuilder.Entity(RecordingRevisionRow).Property<string>("Title").UseCollation("NOCASE");
            modelBuilder.HasDbFunction(() => TimestampStorageClass(default)).HasName("typeof").IsBuiltIn();
            modelBuilder.HasDbFunction(() => SameText(default!, default!))
                .HasTranslation(static arguments => new SqlBinaryExpression(ExpressionType.Equal, arguments[0],
                    new CollateExpression(arguments[1], "BINARY"), typeof(bool), null));
        }

        /// <inheritdoc/>
        protected internal override void StagePayload(Guid workspaceId, string shortKey, string documentId, ReadOnlyMemory<byte> bytes) =>
            DocumentPayloadTable.Stage(this, workspaceId, shortKey, documentId, bytes);
    }
}
