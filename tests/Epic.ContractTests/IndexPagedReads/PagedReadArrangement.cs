using System.Security.Cryptography;
using System.Text;
using Epic.Index;
using Epic.Index.Domain;
using Epic.Infra.Sqlite;
using Epic.Testing;
using Epic.Workspace.Contracts;
using Epic.Workspace.Data.Sql;
using Microsoft.Data.Sqlite;

namespace Epic.ContractTests.IndexPagedReads;

/// <summary>
/// A SQLite database of three workspaces whose indexes hold folders, documents and dossiers, each kept under a key whose
/// order differs from the order of the names or titles and from the order in which they were added.
/// </summary>
/// <remarks>
/// The index <see cref="Key"/> of <see cref="Workspace"/> holds three folders, three documents and three dossiers. The
/// index <see cref="OtherKey"/> of the same workspace and the index <see cref="Key"/> of <see cref="OtherWorkspace"/>
/// hold one of each, with a key that falls between the keys of the first index, so a read that leaves out the index or
/// the workspace lists it.
/// </remarks>
internal sealed class PagedReadArrangement : IDisposable
{
    /// <summary>
    /// The key of the index whose entries are paged.
    /// </summary>
    internal const string Key = "research";

    /// <summary>
    /// The key of another index of <see cref="Workspace"/>.
    /// </summary>
    internal const string OtherKey = "archive";

    /// <summary>
    /// The key of the only index of <see cref="FirstWorkspace"/>.
    /// </summary>
    internal const string NotesKey = "notes";

    /// <summary>
    /// The workspace whose index is paged; its name comes first, its identity second.
    /// </summary>
    internal static readonly Guid Workspace = new("82000000-0000-0000-0000-000000000002");

    /// <summary>
    /// A workspace with the index key <see cref="Key"/> as well; its name comes second, its identity third.
    /// </summary>
    internal static readonly Guid OtherWorkspace = new("83000000-0000-0000-0000-000000000003");

    /// <summary>
    /// A workspace whose name comes last and whose identity comes first.
    /// </summary>
    internal static readonly Guid FirstWorkspace = new("81000000-0000-0000-0000-000000000001");

    /// <summary>
    /// The first folder by identity, named Charlie.
    /// </summary>
    internal static readonly Guid FolderA = new("10000000-0000-0000-0000-00000000000a");

    /// <summary>
    /// The second folder by identity, named Alpha.
    /// </summary>
    internal static readonly Guid FolderB = new("20000000-0000-0000-0000-00000000000b");

    /// <summary>
    /// The third folder by identity, named Bravo.
    /// </summary>
    internal static readonly Guid FolderC = new("30000000-0000-0000-0000-00000000000c");

    /// <summary>
    /// The folder of <see cref="OtherKey"/>, between <see cref="FolderA"/> and <see cref="FolderB"/>.
    /// </summary>
    internal static readonly Guid OtherIndexFolder = new("15000000-0000-0000-0000-000000000015");

    /// <summary>
    /// The folder of <see cref="OtherWorkspace"/>, between <see cref="FolderB"/> and <see cref="FolderC"/>.
    /// </summary>
    internal static readonly Guid OtherWorkspaceFolder = new("25000000-0000-0000-0000-000000000025");

    /// <summary>
    /// The first dossier by identity, saved twice: its head is titled Charlie.
    /// </summary>
    internal static readonly Guid DossierA = new("4a000000-0000-0000-0000-00000000000a");

    /// <summary>
    /// The second dossier by identity, titled Alpha.
    /// </summary>
    internal static readonly Guid DossierB = new("4b000000-0000-0000-0000-00000000000b");

    /// <summary>
    /// The third dossier by identity, titled Bravo.
    /// </summary>
    internal static readonly Guid DossierC = new("4c000000-0000-0000-0000-00000000000c");

    /// <summary>
    /// The first revision of <see cref="DossierA"/>, which is not its head.
    /// </summary>
    internal static readonly Guid DossierAFirstRevision = new("5a000000-0000-0000-0000-000000000001");

    /// <summary>
    /// The head of <see cref="DossierA"/>.
    /// </summary>
    internal static readonly Guid DossierAHead = new("5a000000-0000-0000-0000-000000000002");

    /// <summary>
    /// The only revision of <see cref="DossierB"/>.
    /// </summary>
    internal static readonly Guid DossierBHead = new("5b000000-0000-0000-0000-000000000001");

    /// <summary>
    /// The only revision of <see cref="DossierC"/>.
    /// </summary>
    internal static readonly Guid DossierCHead = new("5c000000-0000-0000-0000-000000000001");

    /// <summary>
    /// The dossier of <see cref="OtherKey"/>, between <see cref="DossierA"/> and <see cref="DossierB"/>.
    /// </summary>
    internal static readonly Guid OtherIndexDossier = new("4a800000-0000-0000-0000-000000000000");

    /// <summary>
    /// The dossier of <see cref="OtherWorkspace"/>, between <see cref="DossierB"/> and <see cref="DossierC"/>.
    /// </summary>
    internal static readonly Guid OtherWorkspaceDossier = new("4b800000-0000-0000-0000-000000000000");

    /// <summary>
    /// The first document by identity, titled Charlie.
    /// </summary>
    internal const string DocumentA = "a0000001";

    /// <summary>
    /// The second document by identity, titled Bravo.
    /// </summary>
    internal const string DocumentB = "b0000002";

    /// <summary>
    /// The third document by identity, titled Alpha.
    /// </summary>
    internal const string DocumentC = "c0000003";

    /// <summary>
    /// The document of <see cref="OtherKey"/>, between <see cref="DocumentA"/> and <see cref="DocumentB"/>.
    /// </summary>
    internal const string OtherIndexDocument = "a5000005";

    /// <summary>
    /// The document of <see cref="OtherWorkspace"/>, between <see cref="DocumentB"/> and <see cref="DocumentC"/>.
    /// </summary>
    internal const string OtherWorkspaceDocument = "b5000005";

    private readonly TemporaryDirectory _directory = new();

    private PagedReadArrangement()
    {
    }

    /// <summary>
    /// The path of the database.
    /// </summary>
    internal string Database => Path.Combine(_directory.Path, "epic.db");

    /// <summary>
    /// The folders of the paged index by identity.
    /// </summary>
    internal static IndexFolder[] Folders { get; } =
    [
        new(FolderA, Workspace, Key, "Charlie"),
        new(FolderB, Workspace, Key, "Alpha"),
        new(FolderC, Workspace, Key, "Bravo"),
    ];

    /// <summary>
    /// The documents of the paged index by identity.
    /// </summary>
    internal static IndexDocument[] Documents { get; } =
    [
        Document(DocumentA, "Charlie"),
        Document(DocumentB, "Bravo"),
        Document(DocumentC, "Alpha"),
    ];

    /// <summary>
    /// The heads of the dossiers of the paged index by identity.
    /// </summary>
    internal static DossierEntry[] Heads { get; } =
    [
        new(DossierA, DossierAHead, "Charlie", ""),
        new(DossierB, DossierBHead, "Alpha", ""),
        new(DossierC, DossierCHead, "Bravo", ""),
    ];

    /// <summary>
    /// Creates the database and adds what it holds.
    /// </summary>
    /// <returns>The arrangement; the caller disposes it.</returns>
    internal static async Task<PagedReadArrangement> CreateAsync()
    {
        var arranged = new PagedReadArrangement();
        try
        {
            await arranged.ArrangeAsync();
            return arranged;
        }
        catch
        {
            arranged.Dispose();
            throw;
        }
    }

    /// <summary>
    /// Opens the storage of the database for a host with a workspace limit.
    /// </summary>
    /// <param name="access">The workspace limit of the host, or null for none.</param>
    /// <returns>The storage.</returns>
    internal IndexTestStore Store(WorkspaceAccess? access = null) => new(Database, new SqliteWorkspaceCatalogQueryService(Database, access));

    /// <summary>
    /// Reads from the sessions of <see cref="Workspace"/>.
    /// </summary>
    /// <typeparam name="T">The answer of the read.</typeparam>
    /// <param name="read">The read.</param>
    /// <returns>The answer.</returns>
    internal Task<T> ReadAsync<T>(Func<IIndexReadSession, Task<T>> read) => Store().ReadAsync(new IndexScope(Workspace), read, CancellationToken.None);

    /// <summary>
    /// Removes the temporary directory, with its database.
    /// </summary>
    public void Dispose() => _directory.Dispose();

    private static IndexDocument Document(string id, string title) =>
        new(id, FolderA, title, "", Encoding.UTF8.GetByteCount(Body(id)), title.ToLowerInvariant() + ".md");

    private static string Body(string id) => "# " + id;

    private async Task ArrangeAsync()
    {
        await TestDatabase.CreateAsync(Database);
        await ExecuteAsync("""
            INSERT INTO Workspaces (WorkspaceId, OrganizationId, Code, Name) VALUES
                ($workspace, $organization, 'alpha', 'Alpha'),
                ($other, $organization, 'bravo', 'Bravo'),
                ($first, $organization, 'charlie', 'Charlie');
            """);
        IndexTestStore store = Store();
        var application = new IndexTestApplication(store);
        await application.Catalogs.CreateIndexAsync(Workspace, Key, "Alpha", "", CancellationToken.None);
        await application.Catalogs.CreateIndexAsync(OtherWorkspace, Key, "Middle", "", CancellationToken.None);
        await application.Catalogs.CreateIndexAsync(Workspace, OtherKey, "Zeta", "", CancellationToken.None);
        await application.Catalogs.CreateIndexAsync(FirstWorkspace, NotesKey, "Notes", "", CancellationToken.None);
        // The folders go in by SQL, because a folder that is created gets a new identity.
        await ExecuteAsync("""
            INSERT INTO IndexFolders (FolderId, WorkspaceId, IndexKey, Name, NameKey) VALUES
                ($folderC, $workspace, 'research', 'Bravo', 'BRAVO'),
                ($folderA, $workspace, 'research', 'Charlie', 'CHARLIE'),
                ($folderB, $workspace, 'research', 'Alpha', 'ALPHA'),
                ($otherIndexFolder, $workspace, 'archive', 'Other index', 'OTHER INDEX'),
                ($otherWorkspaceFolder, $other, 'research', 'Other workspace', 'OTHER WORKSPACE');
            """);
        await AddDocumentsAsync(store, Workspace, Key, FolderA, Documents[1], Documents[2], Documents[0]);
        await AddDocumentsAsync(store, Workspace, OtherKey, OtherIndexFolder, Document(OtherIndexDocument, "Other index"));
        await AddDocumentsAsync(store, OtherWorkspace, Key, OtherWorkspaceFolder, Document(OtherWorkspaceDocument, "Other workspace"));
        await SaveAsync(application, Workspace, Key, new(DossierC, DossierCHead, null, "Bravo", "", "Summary",
            new(new("6c000000-0000-0000-0000-000000000001"), "Main", "Body"), [], [], []));
        DossierPageDraft mainOfA = new(new("6a000000-0000-0000-0000-000000000001"), "Main", "Body");
        await SaveAsync(application, Workspace, Key, new(DossierA, DossierAFirstRevision, null, "Old title", "", "Summary", mainOfA, [], [], []));
        await SaveAsync(application, Workspace, Key, new(DossierB, DossierBHead, null, "Alpha", "", "Summary",
            new(new("6b000000-0000-0000-0000-000000000001"), "Main", "Body"), [], [], []));
        await SaveAsync(application, Workspace, Key, new(DossierA, DossierAHead, DossierAFirstRevision, "Charlie", "", "Summary", mainOfA,
            [], [], []));
        await SaveAsync(application, Workspace, OtherKey, new(OtherIndexDossier, new("5d000000-0000-0000-0000-000000000001"), null,
            "Other index", "", "Summary", new(new("6d000000-0000-0000-0000-000000000001"), "Main", "Body"), [], [], []));
        await SaveAsync(application, OtherWorkspace, Key, new(OtherWorkspaceDossier, new("5e000000-0000-0000-0000-000000000001"), null,
            "Other workspace", "", "Summary", new(new("6e000000-0000-0000-0000-000000000001"), "Main", "Body"), [], [], []));
    }

    private static async Task SaveAsync(IndexTestApplication application, Guid workspace, string shortKey, DossierDraft draft) =>
        await application.Dossiers.SaveDossierAsync(workspace, shortKey, draft, CancellationToken.None);

    // Adds documents in the given order under their fixed identities, which an upload does not take.
    private static async Task AddDocumentsAsync(IndexTestStore store, Guid workspace, string shortKey, Guid folder, params IndexDocument[] documents) =>
        await store.WriteAsync(new IndexScope(workspace), "The documents of the arrangement may not be kept.", session =>
        {
            foreach (IndexDocument document in documents)
            {
                byte[] bytes = Encoding.UTF8.GetBytes(Body(document.Id));
                session.Documents.Add(shortKey, folder, MarkdownDocument.Admit(new DocumentId(document.Id), document.OriginalFileName,
                    bytes.Length, document.Title), Convert.ToHexString(SHA256.HashData(bytes)), bytes);
            }

            return Task.FromResult(new IndexWrite<bool>(true, true));
        }, CancellationToken.None);

    private async Task ExecuteAsync(string sql)
    {
        await using var connection = new SqliteConnection(EpicDatabase.ConnectionString(Database));
        await connection.OpenAsync();
        await using SqliteCommand command = connection.CreateCommand();
        command.CommandText = sql;
        command.Parameters.AddWithValue("$organization", WorkspaceCatalogScope.OrganizationId.ToString("D"));
        command.Parameters.AddWithValue("$workspace", Workspace.ToString("D"));
        command.Parameters.AddWithValue("$other", OtherWorkspace.ToString("D"));
        command.Parameters.AddWithValue("$first", FirstWorkspace.ToString("D"));
        command.Parameters.AddWithValue("$folderA", FolderA.ToString("D"));
        command.Parameters.AddWithValue("$folderB", FolderB.ToString("D"));
        command.Parameters.AddWithValue("$folderC", FolderC.ToString("D"));
        command.Parameters.AddWithValue("$otherIndexFolder", OtherIndexFolder.ToString("D"));
        command.Parameters.AddWithValue("$otherWorkspaceFolder", OtherWorkspaceFolder.ToString("D"));
        await command.ExecuteNonQueryAsync();
    }
}
