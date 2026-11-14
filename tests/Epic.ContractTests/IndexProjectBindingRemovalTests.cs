using System.Security.Cryptography;
using System.Text;
using Epic.Database.Migrations;
using Epic.Index;
using Epic.Index.Data.Sql;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Epic.ContractTests;

[Trait("Requirement", "index-explicit-selection")]
public sealed class IndexProjectBindingRemovalTests
{
    [Fact]
    public async Task Migration_RemovesProjectBindingsAndRetainsWorkspaceIndexDocumentsAndDossiers()
    {
        using var directory = new TemporaryDirectory();
        var path = Path.Combine(directory.Path, "epic.db");
        var workspaceId = Guid.NewGuid();
        await using (EpicDbContext previous = EpicDbContextFactory.Create(path))
        {
            var beforeRemoval = previous.Database.GetMigrations()
                .TakeWhile(migration => !migration.EndsWith("_RemoveIndexProjectWorkspaces", StringComparison.Ordinal)).Last();
            await previous.GetService<IMigrator>().MigrateAsync(beforeRemoval);
            await previous.Database.ExecuteSqlAsync($"INSERT INTO Workspaces (WorkspaceId, OrganizationId, Code, Name) VALUES ({workspaceId.ToString("D")}, {Guid.NewGuid().ToString("D")}, {"retained"}, {"Retained workspace"})");
            await previous.Database.ExecuteSqlAsync($"INSERT INTO IndexProjectWorkspaces (ProjectKey, WorkspaceId) VALUES ({"retired-project"}, {workspaceId.ToString("D")})");
        }

        var services = new ServiceCollection();
        services.AddSingleton<Epic.Workspace.Contracts.IWorkspaceCatalogQueryService>(new Epic.Workspace.Data.Sql.SqliteWorkspaceCatalogQueryService(path));
        services.AddIndexDataSql(path);
        using ServiceProvider provider = services.BuildServiceProvider();
        var documents = new IndexTestApplication(new IndexTestStore(path, provider.GetRequiredService<Epic.Workspace.Contracts.IWorkspaceCatalogQueryService>()));
        documents.Catalogs.CreateIndex(workspaceId, "research", "Retained index", "", CancellationToken.None);
        IndexFolder folder = documents.Catalogs.CreateFolder(workspaceId, "research", "Sources");
        const string markdown = "# Retained source\r\nExact bytes.\r\n";
        var bytes = Encoding.UTF8.GetBytes(markdown);
        var document = new IndexDocument("abcdefgh", folder.Id, "Source", "", bytes.Length, "Source.md");
        await using (EpicDbContext previous = EpicDbContextFactory.Create(path))
        {
            var workspace = workspaceId.ToString("D");
            var digest = Convert.ToHexString(SHA256.HashData(bytes));
            await previous.Database.ExecuteSqlAsync($"""
                INSERT INTO IndexDocuments (WorkspaceId, IndexKey, DocumentId, FolderId, OriginalFileName, FileNameKey,
                    Title, Description, Size, Digest)
                VALUES ({workspace}, 'research', {document.Id}, {folder.Id.ToString("D")}, 'Source.md', 'SOURCE.MD',
                    'Source', '', {bytes.Length}, {digest});
                INSERT INTO IndexDocumentPayloads (WorkspaceId, IndexKey, DocumentId, MarkdownBytes)
                VALUES ({workspace}, 'research', {document.Id}, {bytes});
                """);
        }
        var draft = new DossierDraft(Guid.NewGuid(), Guid.NewGuid(), null, "Retained dossier", "Description", "Retained summary",
            new(Guid.NewGuid(), "Main", "Retained page."), [], [document.Id]);
        documents.Dossiers.SaveDossier(workspaceId, "research", draft, CancellationToken.None);

        await EpicDatabaseMigrator.ApplyAsync(path);
        await EpicDatabaseMigrator.ApplyAsync(path);

        await using EpicDbContext current = EpicDbContextFactory.Create(path);
        Assert.False(current.Database.HasPendingModelChanges());
        Assert.Empty(await current.Database.SqlQueryRaw<string>(
            "SELECT name AS Value FROM sqlite_schema WHERE type = 'table' AND name = 'IndexProjectWorkspaces'").ToListAsync());
        IndexCatalog catalog = documents.Catalogs.Catalog();
        Assert.Contains(catalog.Workspaces, workspace => workspace.Id == workspaceId && workspace.Name == "Retained workspace");
        Assert.Contains(catalog.Indexes, index => index.WorkspaceId == workspaceId && index.ShortKey == "research" && index.Title == "Retained index");
        Assert.Equal(markdown, documents.Documents.ReadMarkdown(workspaceId, "research", document.Id));
        DossierRead dossier = documents.Dossiers.ReadDossier(workspaceId, "research", draft.DossierId, null);
        Assert.Equal("Retained dossier", dossier.Dossier.Title);
        Assert.Equal("Retained summary", dossier.ExecutiveSummary);
        Assert.Equal("Retained page.", dossier.MainPage.Markdown);
        Assert.Equal(document.Id, Assert.Single(dossier.Sources).Id);
    }
}
