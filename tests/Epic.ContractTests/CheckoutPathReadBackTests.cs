using Epic.Database.Migrations;
using Epic.Infra.Git;
using Epic.Reviews.Contracts.PullRequests;
using Epic.Workspace;
using Epic.Workspace.Contracts;
using Epic.Workspace.Data.Sql;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Epic.ContractTests;

/// <summary>
/// Verifies that a checkout path stored in the database is judged again before Git can run in it.
/// </summary>
/// <remarks>
/// Rows are written with SQL, the way a database from another source would arrive, and read through
/// the production Workspace registrations.
/// </remarks>
[Trait("Requirement", "checkout-location")]
public sealed class CheckoutPathReadBackTests
{
    [Theory]
    [InlineData(@"\\attacker\share\repository")]
    [InlineData("//attacker/share/repository")]
    [InlineData(@"\\attacker@SSL\DavWWWRoot\repository")]
    [InlineData(@"\\?\C:\repository")]
    public async Task StoredRemoteCheckoutPath_IsNotPublishedAndGitNeverStarts(string stored)
    {
        using var directory = new TemporaryDirectory();
        (ServiceProvider provider, Guid workspace, Guid repository) = await ArrangeAsync(directory, stored);
        await using ServiceProvider services = provider;
        IWorkspaceRegistrationStorageService registrations = services.GetRequiredService<IWorkspaceRegistrationStorageService>();

        RepositoryCheckout checkout = Assert.Single(services.GetRequiredService<IWorkspaceCatalogQueryService>().ListRepositories(workspace));

        Assert.Equal(repository, checkout.RepositoryId);
        Assert.Null(checkout.CheckoutPath);
        Assert.Null(registrations.CheckoutPath(WorkspaceCatalogScope.OrganizationId, workspace, repository));
        PullRequestAccessException origin = await Assert.ThrowsAsync<PullRequestAccessException>(() =>
            new GitOriginQueryService().GetOriginAsync(checkout.CheckoutPath, CancellationToken.None));
        Assert.Contains("no registered checkout", origin.Message);
        RepositoryChangesException changes = await Assert.ThrowsAsync<RepositoryChangesException>(() =>
            new RepositoryChanges(registrations, new UnexpectedReader()).ListAsync(workspace, repository, "workingTree", null, CancellationToken.None));
        Assert.Contains("no checkout registered", changes.Message);
    }

    [Fact]
    public async Task StoredLocalCheckoutPath_IsPublishedUnchanged()
    {
        using var directory = new TemporaryDirectory();
        string stored = Path.Combine(directory.Path, "repository");
        (ServiceProvider provider, Guid workspace, Guid repository) = await ArrangeAsync(directory, stored);
        await using ServiceProvider services = provider;

        Assert.Equal(stored, Assert.Single(services.GetRequiredService<IWorkspaceCatalogQueryService>().ListRepositories(workspace)).CheckoutPath);
        Assert.Equal(stored, services.GetRequiredService<IWorkspaceRegistrationStorageService>()
            .CheckoutPath(WorkspaceCatalogScope.OrganizationId, workspace, repository));
    }

    private static async Task<(ServiceProvider Provider, Guid Workspace, Guid Repository)> ArrangeAsync(TemporaryDirectory directory, string stored)
    {
        string path = Path.Combine(directory.Path, "epic.db");
        await EpicDatabaseMigrator.ApplyAsync(path);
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
