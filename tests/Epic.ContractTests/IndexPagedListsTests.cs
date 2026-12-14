using Epic.Index;
using Epic.Index.Lists;
using Epic.Infra.Sqlite;
using Epic.Modules.Index;
using Epic.Modules.Index.Composition;
using Epic.Testing;
using Epic.Workspace.Contracts;
using Epic.Workspace.Data.Sql;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;

namespace Epic.ContractTests;

/// <summary>
/// Reads every page of the catalog, the sources and the dossiers with the paged lists of the Index module, composed on
/// the SQLite storage, and compares the joined pages with the whole lists that the Index operations give for the same
/// store. The pages follow the order of the keys of the storage, so both sides are sorted as a reader of the pages sorts.
/// </summary>
[Property("Boundary", "Contract")]
public sealed class IndexPagedListsTests : IDisposable
{
    private const string Key = "k1";

    // Most pages of one walk; a list that does not end within them fails the test that walks it.
    private const int MostPages = 100;

    private static readonly Guid s_zulu = new("10000000-0000-0000-0000-0000000000a1");
    private static readonly Guid s_alpha = new("10000000-0000-0000-0000-0000000000a2");
    private static readonly Guid s_kappa = new("10000000-0000-0000-0000-0000000000c1");
    private static readonly Guid s_beta = new("10000000-0000-0000-0000-0000000000c2");
    private static readonly Guid s_alphaDossier = new("10000000-0000-0000-0000-0000000000c3");
    private static readonly DateTimeOffset s_now = new(2026, 12, 1, 9, 0, 0, TimeSpan.Zero);
    private readonly TemporaryDirectory _directory = new();

    private string Database => Path.Combine(_directory.Path, "epic.db");

    /// <summary>
    /// Releases the database directory.
    /// </summary>
    public void Dispose() => _directory.Dispose();

    [Test]
    [EpicRequirement("REQ-C16")]
    [Arguments("1")]
    [Arguments("300")]
    public async Task CatalogAsync_EveryPageOfASmallSize_JoinsToTheIndexesAndWorkspacesOfTheWholeCatalog(string maxBytes,
        CancellationToken cancellationToken)
    {
        // Arrange
        await using ServiceProvider services = await ComposedStoreAsync(cancellationToken);
        IndexPagedLists sut = services.GetRequiredService<IndexPagedLists>();
        IndexCatalog whole = await services.GetRequiredService<IIndexCatalogs>().CatalogAsync(cancellationToken);

        // Act
        List<IndexCatalogPage> pages = await WalkAsync(after => sut.CatalogAsync(Page(maxBytes, after), cancellationToken), static page => page.Next);

        // Assert
        IndexEntry[] indexes = [.. pages.SelectMany(static page => page.Indexes)];
        IndexWorkspace[] workspaces = [.. pages.SelectMany(static page => page.Workspaces)];
        await Assert.That(indexes.Select(static index => $"{index.WorkspaceId.ToString("D")[^2..]}.{index.ShortKey}"))
            .IsEquivalentTo(["10.k1", "10.k2", "a1.k0", "a2.k3"], CollectionOrdering.Matching);
        await Assert.That(workspaces.Select(static workspace => workspace.Name))
            .IsEquivalentTo(["Fixture workspace", "Zulu", "Alpha"], CollectionOrdering.Matching);
        await Assert.That(IndexEntry.InTitleOrder(indexes).Select(static index => index.Title))
            .IsEquivalentTo(["Alpha", "Beta", "Mu", "Zeta"], CollectionOrdering.Matching);
        await Assert.That(IndexEntry.InTitleOrder(indexes)).IsEquivalentTo(IndexEntry.InTitleOrder(whole.Indexes), CollectionOrdering.Matching);
        await Assert.That(IndexWorkspace.InNameOrder(workspaces)).IsEquivalentTo(IndexWorkspace.InNameOrder(whole.Workspaces), CollectionOrdering.Matching);
    }

    [Test]
    [EpicRequirement("REQ-C16")]
    [Arguments("1")]
    [Arguments("300")]
    public async Task SourcesAsync_EveryPageOfASmallSize_JoinsToTheDocumentsAndFoldersOfTheWholeSources(string maxBytes,
        CancellationToken cancellationToken)
    {
        // Arrange
        await using ServiceProvider services = await ComposedStoreAsync(cancellationToken);
        IndexPagedLists sut = services.GetRequiredService<IndexPagedLists>();
        IndexSources whole = await services.GetRequiredService<IIndexCatalogs>().SourcesAsync(CatalogSeed.Workspace, Key, cancellationToken);

        // Act
        List<IndexSourcesPage> pages = await WalkAsync(after => sut.SourcesAsync(CatalogSeed.Workspace, Key, Page(maxBytes, after), cancellationToken),
            static page => page.Next);

        // Assert
        IndexDocument[] documents = [.. pages.SelectMany(static page => page.Documents)];
        IndexFolder[] folders = [.. pages.SelectMany(static page => page.Folders)];
        await Assert.That(documents.Select(static document => document.Id))
            .IsEquivalentTo(["0123abc0", "0123abca", "0123abcb", "0123abcc"], CollectionOrdering.Matching);
        await Assert.That(IndexDocument.InTitleOrder(documents).Select(static document => document.Title))
            .IsEquivalentTo(["Alpha", "Beta", "Mu", "Zeta"], CollectionOrdering.Matching);
        await Assert.That(IndexFolder.InNameOrder(folders).Select(static folder => folder.Name))
            .IsEquivalentTo(["Archive", "Sources", "notes"], CollectionOrdering.Matching);
        await Assert.That(IndexDocument.InTitleOrder(documents)).IsEquivalentTo(IndexDocument.InTitleOrder(whole.Documents), CollectionOrdering.Matching);
        await Assert.That(IndexFolder.InNameOrder(folders)).IsEquivalentTo(IndexFolder.InNameOrder(whole.Folders), CollectionOrdering.Matching);
    }

    [Test]
    [EpicRequirement("REQ-C16")]
    [Arguments("1")]
    [Arguments("300")]
    public async Task DossiersAsync_EveryPageOfASmallSize_JoinsToTheHeadsOfTheWholeListOfDossiers(string maxBytes, CancellationToken cancellationToken)
    {
        // Arrange
        await using ServiceProvider services = await ComposedStoreAsync(cancellationToken);
        IndexPagedLists sut = services.GetRequiredService<IndexPagedLists>();
        IReadOnlyList<DossierEntry> whole = await services.GetRequiredService<IIndexDossiers>().ListDossiersAsync(CatalogSeed.Workspace, Key, cancellationToken);

        // Act
        List<IndexDossiersPage> pages = await WalkAsync(after => sut.DossiersAsync(CatalogSeed.Workspace, Key, Page(maxBytes, after), cancellationToken),
            static page => page.Next);

        // Assert
        DossierEntry[] dossiers = [.. pages.SelectMany(static page => page.Dossiers)];
        await Assert.That(dossiers.Select(static dossier => dossier.Title)).IsEquivalentTo(["Kappa", "Beta", "Alpha"], CollectionOrdering.Matching);
        await Assert.That(DossierEntry.InTitleOrder(dossiers)).IsEquivalentTo(DossierEntry.InTitleOrder(whole), CollectionOrdering.Matching);
    }

    [Test]
    [EpicRequirement("REQ-C16")]
    public async Task ConfigureServices_LocalStorage_RegistersOnePagedListsAsASingleton()
    {
        // Arrange
        IndexModule module = LocalIndexModule.Create(Database);
        var services = new ServiceCollection();

        // Act
        module.ConfigureServices(services);

        // Assert
        await Assert.That(services.Where(static service => service.ServiceType == typeof(IndexPagedLists)).Select(static service => service.Lifetime))
            .IsEquivalentTo([ServiceLifetime.Singleton], CollectionOrdering.Matching);
    }

    /// <summary>
    /// Asks for a page of a size, behind a cursor or from the start.
    /// </summary>
    /// <param name="maxBytes">The size, as a request writes it.</param>
    /// <param name="after">The cursor, or <see langword="null"/> for the first page.</param>
    /// <returns>The request.</returns>
    private static IndexPageRequest Page(string maxBytes, string? after) => IndexPageRequest.Read([maxBytes], after is null ? [] : [after]);

    /// <summary>
    /// Reads the pages of a list from the first to the last, following their cursors, and stops after
    /// <see cref="MostPages"/> pages.
    /// </summary>
    /// <typeparam name="TPage">The page of the list.</typeparam>
    /// <param name="read">Reads the page behind a cursor.</param>
    /// <param name="next">The cursor of a page.</param>
    /// <returns>The pages in the order they were read.</returns>
    private static async Task<List<TPage>> WalkAsync<TPage>(Func<string?, Task<TPage>> read, Func<TPage, string?> next)
    {
        List<TPage> pages = [];
        string? after = null;
        for (int number = 0; number < MostPages; number++)
        {
            TPage page = await read(after);
            pages.Add(page);
            after = next(page);
            if (after is null)
            {
                break;
            }
        }

        return pages;
    }

    /// <summary>
    /// Composes the Index module on a new SQLite store, and fills the store through the operations of the module: three
    /// workspaces, four indexes, three folders, four documents and three dossiers, of which the order of the keys
    /// differs from the order of the names and titles.
    /// </summary>
    /// <param name="cancellationToken">Cancels the arrangement.</param>
    /// <returns>The composed services, which the caller disposes.</returns>
    private async Task<ServiceProvider> ComposedStoreAsync(CancellationToken cancellationToken)
    {
        await TestDatabase.CreateAsync(Database, cancellationToken);
        await CatalogSeed.EnsureRepositoryAsync(Database, cancellationToken: cancellationToken);
        await WorkspacesAsync(cancellationToken);
        var services = new ServiceCollection();
        LocalIndexModule.Create(Database).ConfigureServices(services);
        services.AddSingleton<IWorkspaceCatalogQueryService>(new SqliteWorkspaceCatalogQueryService(Database));
        services.AddSingleton<TimeProvider>(new StoppedClock(s_now));
        ServiceProvider provider = services.BuildServiceProvider();
        IIndexCatalogs catalogs = provider.GetRequiredService<IIndexCatalogs>();
        IIndexDocuments documents = provider.GetRequiredService<IIndexDocuments>();
        IIndexDossiers dossiers = provider.GetRequiredService<IIndexDossiers>();
        await catalogs.CreateIndexAsync(CatalogSeed.Workspace, Key, "Zeta", "", cancellationToken);
        await catalogs.CreateIndexAsync(CatalogSeed.Workspace, "k2", "Mu", "", cancellationToken);
        await catalogs.CreateIndexAsync(s_zulu, "k0", "Beta", "", cancellationToken);
        await catalogs.CreateIndexAsync(s_alpha, "k3", "Alpha", "", cancellationToken);
        await catalogs.CreateFolderAsync(CatalogSeed.Workspace, Key, "Sources", cancellationToken);
        await catalogs.CreateFolderAsync(CatalogSeed.Workspace, Key, "notes", cancellationToken);
        await catalogs.CreateFolderAsync(CatalogSeed.Workspace, Key, "Archive", cancellationToken);
        await documents.AdmitDocumentAsync(Document("0123abca", "Archive", "Zeta"), cancellationToken);
        await documents.AdmitDocumentAsync(Document("0123abcc", "notes", "Mu"), cancellationToken);
        await documents.AdmitDocumentAsync(Document("0123abcb", "Archive", "Alpha"), cancellationToken);
        await documents.AdmitDocumentAsync(Document("0123abc0", "Sources", "Beta"), cancellationToken);
        await dossiers.SaveDossierAsync(CatalogSeed.Workspace, Key, Dossier(s_kappa, "e1", null, "Old title", "f1"), cancellationToken);
        await dossiers.SaveDossierAsync(CatalogSeed.Workspace, Key, Dossier(s_beta, "e2", null, "Beta", "f2"), cancellationToken);
        await dossiers.SaveDossierAsync(CatalogSeed.Workspace, Key, Dossier(s_alphaDossier, "e3", null, "Alpha", "f3"), cancellationToken);
        await dossiers.SaveDossierAsync(CatalogSeed.Workspace, Key, Dossier(s_kappa, "e4", "e1", "Kappa", "f1"), cancellationToken);
        return provider;
    }

    /// <summary>
    /// A document of the index of the tests, under its own ID, in a folder of that index.
    /// </summary>
    /// <param name="documentId">The ID of the document.</param>
    /// <param name="folder">The name of the folder.</param>
    /// <param name="title">The title of the document.</param>
    /// <returns>The command that admits it.</returns>
    private static AdmitDocumentCommand Document(string documentId, string folder, string title) =>
        new(new(CatalogSeed.Workspace, Key), documentId, folder, $"{documentId}.md", title, null,
            Convert.ToBase64String("# Evidence\n"u8.ToArray()));

    /// <summary>
    /// A revision of a dossier without sources, with one main page.
    /// </summary>
    /// <param name="dossierId">The ID of the dossier.</param>
    /// <param name="revision">The last two digits of the ID of the revision.</param>
    /// <param name="expected">The last two digits of the ID of the revision it follows, or <see langword="null"/> for a new dossier.</param>
    /// <param name="title">The title of the dossier.</param>
    /// <param name="page">The last two digits of the ID of the main page.</param>
    /// <returns>The draft.</returns>
    private static DossierDraft Dossier(Guid dossierId, string revision, string? expected, string title, string page) =>
        new(dossierId, Id(revision), expected is null ? null : Id(expected), title, "", "Summary", new(Id(page), "Main", "Body"), [], []);

    /// <summary>
    /// An ID of the tests that ends in two given digits.
    /// </summary>
    /// <param name="digits">The last two digits.</param>
    /// <returns>The ID.</returns>
    private static Guid Id(string digits) => new($"10000000-0000-0000-0000-0000000000{digits}");

    /// <summary>
    /// Registers two workspaces beside the fixture workspace, whose IDs follow it and whose names do not.
    /// </summary>
    /// <param name="cancellationToken">Cancels the insert.</param>
    /// <returns>Completion when the workspaces are committed.</returns>
    private async Task WorkspacesAsync(CancellationToken cancellationToken)
    {
        await using var connection = new SqliteConnection(EpicDatabase.ConnectionString(Database, SqliteOpenMode.ReadWrite));
        await connection.OpenAsync(cancellationToken);
        await using SqliteCommand command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO Workspaces (WorkspaceId, OrganizationId, Code, Name) VALUES
                ($zulu, $organization, 'zulu', 'Zulu'),
                ($alpha, $organization, 'alpha', 'Alpha');
            """;
        command.Parameters.AddWithValue("$organization", WorkspaceCatalogScope.OrganizationId.ToString("D"));
        command.Parameters.AddWithValue("$zulu", s_zulu.ToString("D"));
        command.Parameters.AddWithValue("$alpha", s_alpha.ToString("D"));
        await command.ExecuteNonQueryAsync(cancellationToken);
    }
}
