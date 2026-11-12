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
        await using (var previous = EpicDbContextFactory.Create(path))
        {
            var beforeRemoval = previous.Database.GetMigrations()
                .TakeWhile(migration => !migration.EndsWith("_RemoveIndexProjectWorkspaces", StringComparison.Ordinal)).Last();
            await previous.GetService<IMigrator>().MigrateAsync(beforeRemoval);
            await previous.Database.ExecuteSqlAsync($"INSERT INTO Workspaces (WorkspaceId, OrganizationId, Code, Name) VALUES ({workspaceId.ToString("D")}, {Guid.NewGuid().ToString("D")}, {"retained"}, {"Retained workspace"})");
            await previous.Database.ExecuteSqlAsync($"INSERT INTO IndexProjectWorkspaces (ProjectKey, WorkspaceId) VALUES ({"retired-project"}, {workspaceId.ToString("D")})");
        }

        var services = new ServiceCollection();
        services.AddIndexDataSql(path);
        using var provider = services.BuildServiceProvider();
        var documents = new IndexDocuments(provider.GetRequiredService<IIndexStorageService>());
        documents.CreateIndex(workspaceId, "research", "Retained index", "", CancellationToken.None);
        var folder = documents.CreateFolder(workspaceId, "research", "Sources");
        const string markdown = "# Retained source\r\nExact bytes.\r\n";
        var document = documents.Upload(workspaceId, "research", folder.Id, "Source.md",
            Convert.ToBase64String(Encoding.UTF8.GetBytes(markdown)), null, null, CancellationToken.None);
        var draft = new DossierDraft(Guid.NewGuid(), Guid.NewGuid(), null, "Retained dossier", "Description", "Retained summary",
            new(Guid.NewGuid(), "Main", "Retained page."), [], [document.Id]);
        documents.SaveDossier(workspaceId, "research", draft, CancellationToken.None);

        await EpicDatabaseMigrator.ApplyAsync(path);
        await EpicDatabaseMigrator.ApplyAsync(path);

        await using var current = EpicDbContextFactory.Create(path);
        Assert.False(current.Database.HasPendingModelChanges());
        Assert.Empty(await current.Database.SqlQueryRaw<string>(
            "SELECT name AS Value FROM sqlite_schema WHERE type = 'table' AND name = 'IndexProjectWorkspaces'").ToListAsync());
        var catalog = documents.Catalog();
        Assert.Contains(catalog.Workspaces, workspace => workspace.Id == workspaceId && workspace.Name == "Retained workspace");
        Assert.Contains(catalog.Indexes, index => index.WorkspaceId == workspaceId && index.ShortKey == "research" && index.Title == "Retained index");
        Assert.Equal(markdown, documents.ReadMarkdown(workspaceId, "research", document.Id));
        var dossier = documents.ReadDossier(workspaceId, "research", draft.DossierId, null);
        Assert.Equal("Retained dossier", dossier.Dossier.Title);
        Assert.Equal("Retained summary", dossier.ExecutiveSummary);
        Assert.Equal("Retained page.", dossier.MainPage.Markdown);
        Assert.Equal(document.Id, Assert.Single(dossier.Sources).Id);
    }
}
