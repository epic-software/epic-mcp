using System.Text.Json;
using Epic.Database.Migrations;
using Epic.Index;
using Epic.Index.Data.Sql;
using Epic.Index.Domain;
using Epic.Reviews;
using Epic.Reviews.Contracts;
using Epic.Reviews.Contracts.Findings;
using Epic.Reviews.Data.Sql;
using Epic.Reviews.Domain.PullRequests;
using Epic.Reviews.Findings;
using Epic.Workspace.Contracts;
using Epic.Workspace.Data.Sql;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;

namespace Epic.ContractTests;

/// <summary>
/// Verifies that module data survives repeated preparation and references repositories independently.
/// </summary>
[Property("Requirement", "module-persistence-boundaries")]
public sealed class ModulePersistenceBoundaryTests : IDisposable
{
    private readonly TemporaryDirectory _directory = new();
    private EpicDbContext Sut => EpicDbContextFactory.Create(Path.Combine(_directory.Path, "epic.db"));

    public void Dispose() => _directory.Dispose();

    /// <summary>
    /// Protects existing module data while keeping it free of dependencies on another owner's tables.
    /// </summary>
    [Test]
    public async Task Preparation_RetainsReviewsAndIndexesWithoutCrossOwnerForeignKeys()
    {
        // Arrange
        string path = Path.Combine(_directory.Path, "epic.db");
        var workspace = Guid.NewGuid();
        var repository = Guid.NewGuid();
        await EpicDatabaseMigrator.ApplyAsync(path);
        await using (EpicDbContext prepared = Sut)
        {
            string organization = WorkspaceCatalogScope.OrganizationId.ToString("D");
            prepared.InsertWorkspace(workspace.ToString("D"), organization, "retained", "Retained workspace");
            prepared.InsertRepository(repository.ToString("D"), organization, "Local");
            prepared.InsertCheckout(repository.ToString("D"), workspace.ToString("D"), organization, "Repository", "REPO", null);
            var connection = Guid.NewGuid().ToString("D");
            prepared.InsertProvider(connection, organization, "GitHub", "https://github.com");
            prepared.InsertRemote(repository.ToString("D"), 0, organization, "https://github.com/example/repository",
                connection, "example/repository", JsonSerializer.Serialize(new ProviderRepositoryDto("github", "example", "native-repository")));
        }

        var services = new ServiceCollection();
        services.AddWorkspacePersistence(path);
        services.AddReviewsPersistence(path);
        services.AddIndexDataSql(path);
        await using ServiceProvider provider = services.BuildServiceProvider();
        var findingService = new FindingService(provider.GetRequiredService<IFindingStorageService>(), provider.GetRequiredService<IWorkspaceCatalogQueryService>(), TimeProvider.System);
        var request = new RegisterFindingRequest("retained-operation", "Retained finding", "Description", "Owner", "repo",
            "revision", 1, "High", "", repository);
        FindingResponse finding = await findingService.RegisterAsync(request, CancellationToken.None);
        IWorkspaceCatalogQueryService catalog = provider.GetRequiredService<IWorkspaceCatalogQueryService>();
        var reviews = new SqlitePullRequestReviewStorageService(ReviewAdapters.UnitOfWork(path), catalog, catalog);
        var pull = new PullRequest(new("github", "example", "native-repository"), 42, null, null, "feature", "main",
            "Retained pull request", "open", false, "Author", null, null, null, DateTimeOffset.UtcNow);
        await reviews.SelectForReviewAsync(workspace, repository, pull, CancellationToken.None);
        IIndexCatalogStore index = provider.GetRequiredService<IIndexCatalogStore>();
        index.CreateIndex(new KnowledgeIndex(workspace, "retained", "Retained index", ""), CancellationToken.None);

        await EpicDatabaseMigrator.ApplyAsync(path);

        // Act
        FindingResponse actual = await findingService.RegisterAsync(request, CancellationToken.None);

        // Assert
        await Assert.That(actual).IsEqualTo(finding);
        await Assert.That(await reviews.ListAsync(workspace, CancellationToken.None)).HasSingleItem();
        await Assert.That((await index.CatalogAsync(CancellationToken.None)).Indexes).HasSingleItem();
        await using EpicDbContext current = Sut;
        await Assert.That(current.Database.HasPendingModelChanges()).IsFalse();
        foreach (string table in new[] { "ContentRevisions", "PullRequests", "Indexes" })
        {
            string[] principals = await current.Database.SqlQuery<string>(
                $"SELECT \"table\" AS Value FROM pragma_foreign_key_list({table})").ToArrayAsync();
            await Assert.That(principals).DoesNotContain("Repositories");
            await Assert.That(principals).DoesNotContain("Workspaces");
        }
        await Assert.That(await current.Database.SqlQueryRaw<string>(
            "SELECT \"table\" AS Value FROM pragma_foreign_key_list('Findings')").ToArrayAsync()).IsNotEmpty();

        var unregistered = Guid.NewGuid();
        // Findings reference repositories without a foreign key, but admission still requires a catalog registration.
        await Assert.That(() => findingService.RegisterAsync(request with { OperationKey = "independent-operation", RepositoryId = unregistered }, CancellationToken.None).AsTask()).ThrowsExactly<ReviewValidationException>();
        await Assert.That(catalog.FindRepository(unregistered)).IsNull();
        await Assert.That(await current.Database.SqlQueryRaw<int>("SELECT count(*) AS Value FROM Repositories").SingleAsync()).IsEqualTo(1);
        await Assert.That(await current.Database.SqlQueryRaw<int>("SELECT count(*) AS Value FROM Findings").SingleAsync()).IsEqualTo(1);
        await Assert.That(() => index.CreateIndex(
            new KnowledgeIndex(Guid.NewGuid(), "invalid", "Invalid", ""), CancellationToken.None)).ThrowsExactly<ArgumentException>();
    }
}
