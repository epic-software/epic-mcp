using System.Text.Json;
using Epic.Database.Migrations;
using Epic.Index;
using Epic.Index.Data.Sql;
using Epic.Index.Domain;
using Epic.Reviews;
using Epic.Reviews.Data.Sql;
using Epic.Reviews.Domain.PullRequests;
using Epic.Workspace.Contracts;
using Epic.Workspace.Data.Sql;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Epic.ContractTests;

/// <summary>
/// Verifies the schema transition with retained data and independent repository references.
/// </summary>
[Trait("Requirement", "module-persistence-boundaries")]
public sealed class ModulePersistenceBoundaryTests
{
    /// <summary>
    /// Protects existing module data while removing dependencies on another owner's tables.
    /// </summary>
    [Fact]
    public async Task Migration_RetainsReviewsAndIndexesAndRemovesCrossOwnerForeignKeys()
    {
        using var directory = new TemporaryDirectory();
        string path = Path.Combine(directory.Path, "epic.db");
        var workspace = Guid.NewGuid();
        var repository = Guid.NewGuid();
        await using (EpicDbContext previous = EpicDbContextFactory.Create(path))
        {
            string prior = previous.Database.GetMigrations()
                .TakeWhile(migration => !migration.EndsWith("_IsolateModulePersistence", StringComparison.Ordinal)).Last();
            await previous.GetService<IMigrator>().MigrateAsync(prior);
            string organization = WorkspaceCatalogScope.OrganizationId.ToString("D");
            previous.InsertWorkspace(workspace.ToString("D"), organization, "retained", "Retained workspace");
            previous.InsertRepository(repository.ToString("D"), organization, "Local");
            previous.InsertCheckout(repository.ToString("D"), workspace.ToString("D"), organization, "Repository", "REPO", null);
            var connection = Guid.NewGuid().ToString("D");
            previous.InsertProvider(connection, organization, "GitHub", "https://github.com");
            previous.InsertRemote(repository.ToString("D"), 0, organization, "https://github.com/example/repository",
                connection, "example/repository", JsonSerializer.Serialize(new ProviderRepositoryDto("github", "example", "native-repository")));
        }

        var services = new ServiceCollection();
        services.AddWorkspacePersistence(path);
        services.AddReviewsPersistence(path);
        services.AddIndexDataSql(path);
        await using ServiceProvider provider = services.BuildServiceProvider();
        var findingService = new FindingService(provider.GetRequiredService<IFindingStorageService>());
        var request = new RegisterFinding("retained-operation", "Retained finding", "Description", "Owner", "repo",
            "revision", 1, "High", "", repository);
        Finding finding = await findingService.RegisterAsync(request, CancellationToken.None);
        IWorkspaceCatalogQueryService catalog = provider.GetRequiredService<IWorkspaceCatalogQueryService>();
        var reviews = new SqlitePullRequestReviewStorageService(path, catalog);
        var pull = new PullRequest(new("github", "example", "native-repository"), 42, null, null, "feature", "main",
            "Retained pull request", "open", false, "Author", null, null, null, DateTimeOffset.UtcNow);
        await reviews.RetainAsync(workspace, repository, pull, CancellationToken.None);
        IIndexCatalogStore index = provider.GetRequiredService<IIndexCatalogStore>();
        index.CreateIndex(new KnowledgeIndex(workspace, "retained", "Retained index", ""), CancellationToken.None);

        await EpicDatabaseMigrator.ApplyAsync(path);

        Assert.Equal(finding, await findingService.RegisterAsync(request, CancellationToken.None));
        Assert.Single(await reviews.ListAsync(workspace, CancellationToken.None));
        Assert.Single(index.Catalog().Indexes);
        await using EpicDbContext current = EpicDbContextFactory.Create(path);
        Assert.False(current.Database.HasPendingModelChanges());
        foreach (string table in new[] { "ContentRevisions", "PullRequests", "Indexes" })
        {
            string[] principals = await current.Database.SqlQuery<string>(
                $"SELECT \"table\" AS Value FROM pragma_foreign_key_list({table})").ToArrayAsync();
            Assert.DoesNotContain("Repositories", principals);
            Assert.DoesNotContain("Workspaces", principals);
        }
        Assert.NotEmpty(await current.Database.SqlQueryRaw<string>(
            "SELECT \"table\" AS Value FROM pragma_foreign_key_list('Findings')").ToArrayAsync());

        var unregistered = Guid.NewGuid();
        await findingService.RegisterAsync(request with { OperationKey = "independent-operation", RepositoryId = unregistered }, CancellationToken.None);
        Assert.Null(catalog.FindRepository(unregistered));
        Assert.Equal(1, await current.Database.SqlQueryRaw<int>("SELECT count(*) AS Value FROM Repositories").SingleAsync());
        Assert.Throws<ArgumentException>(() => index.CreateIndex(
            new KnowledgeIndex(Guid.NewGuid(), "invalid", "Invalid", ""), CancellationToken.None));
    }
}
