using Epic.Database.Migrations;
using Epic.Infra.Git;
using Epic.Reviews.Contracts.PullRequests;
using Epic.Workspace;
using Epic.Workspace.Contracts;
using Epic.Workspace.Data.Sql;
using Microsoft.Extensions.DependencyInjection;

namespace Epic.ContractTests;

/// <summary>
/// Verifies that a checkout path stored in the database is judged again before Git can run in it.
/// </summary>
/// <remarks>
/// Rows are written with SQL, the way a database from another source would arrive, and read through
/// the production Workspace registrations.
/// </remarks>
[Property("Requirement", "checkout-location")]
public sealed class CheckoutPathReadBackTests
{
    private GitOriginQueryService Sut { get; } = new GitOriginQueryService();

    [Test]
    [Arguments(@"\\attacker\share\repository")]
    [Arguments("//attacker/share/repository")]
    [Arguments(@"\\attacker@SSL\DavWWWRoot\repository")]
    [Arguments(@"\\?\C:\repository")]
    public async Task StoredRemoteCheckoutPath_IsNotPublishedAndGitNeverStarts(string stored)
    {
        // Arrange
        using var directory = new TemporaryDirectory();
        (ServiceProvider provider, Guid workspace, Guid repository) = await ArrangeAsync(directory, stored);
        await using ServiceProvider services = provider;
        IWorkspaceRegistrationStorageService registrations = services.GetRequiredService<IWorkspaceRegistrationStorageService>();

        // Act
        IReadOnlyList<RepositoryCheckout> actual = services.GetRequiredService<IWorkspaceCatalogQueryService>().ListRepositories(workspace);

        // Assert
        RepositoryCheckout checkout = await Assert.That(actual).HasSingleItem();

        await Assert.That(checkout.RepositoryId).IsEqualTo(repository);
        await Assert.That(checkout.CheckoutPath).IsNull();
        await Assert.That(registrations.CheckoutPath(WorkspaceCatalogScope.OrganizationId, workspace, repository)).IsNull();
        PullRequestAccessException origin = (await Assert.That(() =>
            Sut.GetOriginAsync(checkout.CheckoutPath, CancellationToken.None)).ThrowsExactly<PullRequestAccessException>())!;
        await Assert.That(origin.Message).Contains("no registered checkout");
        RepositoryChangesException changes = (await Assert.That(() =>
            new RepositoryChanges(registrations, new UnexpectedReader()).ListAsync(workspace, repository, "workingTree", null, CancellationToken.None)).ThrowsExactly<RepositoryChangesException>())!;
        await Assert.That(changes.Message).Contains("no checkout registered");
    }

    [Test]
    public async Task StoredLocalCheckoutPath_IsPublishedUnchanged()
    {
        // Arrange
        using var directory = new TemporaryDirectory();
        string stored = Path.Combine(directory.Path, "repository");
        (ServiceProvider provider, Guid workspace, Guid repository) = await ArrangeAsync(directory, stored);
        await using ServiceProvider services = provider;

        // Act
        var actual = (services.GetRequiredService<IWorkspaceCatalogQueryService>().ListRepositories(workspace).Single()).CheckoutPath;

        // Assert
        await Assert.That(actual).IsEqualTo(stored);
        await Assert.That(services.GetRequiredService<IWorkspaceRegistrationStorageService>()
            .CheckoutPath(WorkspaceCatalogScope.OrganizationId, workspace, repository)).IsEqualTo(stored);
    }

    private static async Task<(ServiceProvider Provider, Guid Workspace, Guid Repository)> ArrangeAsync(TemporaryDirectory directory, string stored)
    {
        string path = Path.Combine(directory.Path, "epic.db");
        await Epic.Testing.TestDatabase.CreateAsync(path);
        var workspace = Guid.NewGuid();
        var repository = Guid.NewGuid();
        string organization = WorkspaceCatalogScope.OrganizationId.ToString("D");
        await using (EpicDbContext db = EpicDbContextFactory.Create(path))
        {
            db.InsertWorkspace(workspace.ToString("D"), organization, "workspace", "Workspace");
            db.InsertRepository(repository.ToString("D"), organization, "Local");
            db.InsertCheckout(repository.ToString("D"), workspace.ToString("D"), organization, "Repository", "REPOSITORY", stored);
        }

        var services = new ServiceCollection();
        services.AddWorkspacePersistence(path, WorkspaceAccess.Unrestricted);
        return (services.BuildServiceProvider(), workspace, repository);
    }

    private sealed class UnexpectedReader : IRepositoryDiffReader
    {
        public Task<RepositoryChangeList> ListAsync(string checkout, string comparison, string? commit, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("Git must not run for a checkout path that was not published.");

        public Task<RepositoryCommit[]> CommitsAsync(string checkout, string? query, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("Git must not run for a checkout path that was not published.");

        public Task<RepositoryPatch> PatchAsync(string checkout, RepositoryChangeList changes, RepositoryChangedFile file, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("Git must not run for a checkout path that was not published.");
    }
}
