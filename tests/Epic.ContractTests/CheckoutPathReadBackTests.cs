using Epic.Database.Migrations;
using Epic.Infra.Git;
using Epic.Reviews.Contracts.PullRequests;
using Epic.Workspace;
using Epic.Workspace.Contracts;
using Epic.Workspace.Data.Sql;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Epic.ContractTests;

/// <summary>
/// Verifies that a checkout path is judged again before Git can run in it, whether the database stores
/// the path or the path is derived from the stored workspace folder.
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
        IWorkspaceCheckoutLookup registrations = services.GetRequiredService<IWorkspaceCheckoutLookup>();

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
        await Assert.That(services.GetRequiredService<IWorkspaceCheckoutLookup>()
            .CheckoutPath(WorkspaceCatalogScope.OrganizationId, workspace, repository)).IsEqualTo(stored);
    }

    [Test]
    public async Task ManagedCheckout_IsPublishedBelowTheWorkspaceFolderAtEveryReadSite()
    {
        // Arrange
        using var directory = new TemporaryDirectory();
        string folder = Path.Combine(directory.Path, "lab");
        string expected = Path.Combine(folder, "repos", "Repository");
        Directory.CreateDirectory(Path.Combine(expected, ".git"));
        (ServiceProvider provider, Guid workspace, Guid repository) = await ArrangeAsync(directory, null, folder);
        await using ServiceProvider services = provider;

        // Act
        var actual = (services.GetRequiredService<IWorkspaceCatalogQueryService>().ListRepositories(workspace).Single()).CheckoutPath;

        // Assert
        await Assert.That(actual).IsEqualTo(expected);
        await Assert.That(services.GetRequiredService<IWorkspaceCheckoutLookup>()
            .CheckoutPath(WorkspaceCatalogScope.OrganizationId, workspace, repository)).IsEqualTo(expected);
        await Assert.That(services.GetRequiredService<IWorkspaceHostedCheckoutReader>()
            .ReadCheckout(workspace, repository, CancellationToken.None)!.Path).IsEqualTo(expected);
    }

    [Test]
    public async Task ManagedCheckout_WithoutManagedGitMetadata_IsUnavailableToGitConsumers()
    {
        using var directory = new TemporaryDirectory();
        string folder = Path.Combine(directory.Path, "lab");
        Directory.CreateDirectory(Path.Combine(folder, "repos", "Repository"));
        (ServiceProvider provider, Guid workspace, Guid repository) = await ArrangeAsync(directory, null, folder);
        await using ServiceProvider services = provider;
        var files = new WorkspaceCheckoutFiles();
        var checkout = new WorkspaceCheckoutAccess(services.GetRequiredService<IWorkspaceCheckoutStore>(), files);

        await Assert.That(checkout.Resolve(workspace, repository, CancellationToken.None).Eligibility).IsEqualTo(ReviewWorktreeEligibility.MissingCheckout);
        await Assert.That(services.GetRequiredService<IWorkspaceHostedCheckoutReader>().ReadCheckout(workspace, repository, CancellationToken.None)).IsNull();
        await Assert.That(() => new RepositoryChanges(checkout, new UnexpectedReader()).ListAsync(workspace, repository, "workingTree", null,
            CancellationToken.None)).ThrowsExactly<RepositoryChangesException>();
    }

    [Test]
    public async Task StoredCheckoutPath_WinsOverTheWorkspaceFolder()
    {
        // Arrange
        using var directory = new TemporaryDirectory();
        string stored = Path.Combine(directory.Path, "elsewhere", "repository");
        (ServiceProvider provider, Guid workspace, Guid repository) = await ArrangeAsync(directory, stored, Path.Combine(directory.Path, "lab"));
        await using ServiceProvider services = provider;

        // Act
        var actual = (services.GetRequiredService<IWorkspaceCatalogQueryService>().ListRepositories(workspace).Single()).CheckoutPath;

        // Assert
        await Assert.That(actual).IsEqualTo(stored);
        await Assert.That(services.GetRequiredService<IWorkspaceCheckoutLookup>()
            .CheckoutPath(WorkspaceCatalogScope.OrganizationId, workspace, repository)).IsEqualTo(stored);
        await Assert.That(services.GetRequiredService<IWorkspaceHostedCheckoutReader>()
            .ReadCheckout(workspace, repository, CancellationToken.None)!.Path).IsEqualTo(stored);
    }

    [Test]
    public async Task StoredRemoteCheckoutPath_DoesNotFallBackToTheWorkspaceFolder()
    {
        // Arrange
        using var directory = new TemporaryDirectory();
        (ServiceProvider provider, Guid workspace, Guid repository) =
            await ArrangeAsync(directory, @"\\attacker\share\repository", Path.Combine(directory.Path, "lab"));
        await using ServiceProvider services = provider;

        // Act
        var actual = (services.GetRequiredService<IWorkspaceCatalogQueryService>().ListRepositories(workspace).Single()).CheckoutPath;

        // Assert
        await Assert.That(actual).IsNull();
        await Assert.That(services.GetRequiredService<IWorkspaceCheckoutLookup>()
            .CheckoutPath(WorkspaceCatalogScope.OrganizationId, workspace, repository)).IsNull();
        await Assert.That(services.GetRequiredService<IWorkspaceHostedCheckoutReader>()
            .ReadCheckout(workspace, repository, CancellationToken.None)).IsNull();
    }

    [Test]
    [Arguments(@"\\attacker\share\lab")]
    [Arguments("//attacker/share/lab")]
    [Arguments(@"\\attacker@SSL\DavWWWRoot\lab")]
    [Arguments(@"\\?\C:\lab")]
    [Arguments("lab")]
    [Arguments("")]
    public async Task StoredWorkspaceFolderThatIsNoLocalFolder_PublishesNoManagedPath(string folder)
    {
        // Arrange
        using var directory = new TemporaryDirectory();
        (ServiceProvider provider, Guid workspace, Guid repository) = await ArrangeAsync(directory, null, folder);
        await using ServiceProvider services = provider;

        // Act
        var actual = (services.GetRequiredService<IWorkspaceCatalogQueryService>().ListRepositories(workspace).Single()).CheckoutPath;

        // Assert
        await Assert.That(actual).IsNull();
        await Assert.That(services.GetRequiredService<IWorkspaceCheckoutLookup>()
            .CheckoutPath(WorkspaceCatalogScope.OrganizationId, workspace, repository)).IsNull();
        await Assert.That(services.GetRequiredService<IWorkspaceHostedCheckoutReader>()
            .ReadCheckout(workspace, repository, CancellationToken.None)).IsNull();
    }

    [Test]
    [Arguments("..")]
    [Arguments(@"..\..\outside")]
    [Arguments("nested/outside")]
    public async Task StoredCheckoutNameThatIsNoDirectoryName_PublishesNoManagedPath(string checkoutName)
    {
        // Arrange
        using var directory = new TemporaryDirectory();
        (ServiceProvider provider, Guid workspace, Guid repository) =
            await ArrangeAsync(directory, null, Path.Combine(directory.Path, "lab"), checkoutName);
        await using ServiceProvider services = provider;

        // Act
        var actual = (services.GetRequiredService<IWorkspaceCatalogQueryService>().ListRepositories(workspace).Single()).CheckoutPath;

        // Assert
        await Assert.That(actual).IsNull();
        await Assert.That(services.GetRequiredService<IWorkspaceCheckoutLookup>()
            .CheckoutPath(WorkspaceCatalogScope.OrganizationId, workspace, repository)).IsNull();
    }

    [Test]
    public async Task CheckoutWithoutAPathOrAWorkspaceFolder_PublishesNothing()
    {
        // Arrange
        using var directory = new TemporaryDirectory();
        (ServiceProvider provider, Guid workspace, Guid repository) = await ArrangeAsync(directory, null);
        await using ServiceProvider services = provider;

        // Act
        var actual = (services.GetRequiredService<IWorkspaceCatalogQueryService>().ListRepositories(workspace).Single()).CheckoutPath;

        // Assert
        await Assert.That(actual).IsNull();
        await Assert.That(services.GetRequiredService<IWorkspaceCheckoutLookup>()
            .CheckoutPath(WorkspaceCatalogScope.OrganizationId, workspace, repository)).IsNull();
    }

    private static async Task<(ServiceProvider Provider, Guid Workspace, Guid Repository)> ArrangeAsync(
        TemporaryDirectory directory, string? stored, string? folder = null, string checkoutName = "Repository")
    {
        string path = Path.Combine(directory.Path, "epic.db");
        await Epic.Testing.TestDatabase.CreateAsync(path);
        var workspace = Guid.NewGuid();
        var repository = Guid.NewGuid();
        string organization = WorkspaceCatalogScope.OrganizationId.ToString("D");
        await using (EpicDbContext db = EpicDbContextFactory.Create(path))
        {
            db.InsertWorkspace(workspace.ToString("D"), organization, "workspace", "Workspace");
            db.InsertRepository(repository.ToString("D"), organization, workspace.ToString("D"), "Local");
            db.InsertCheckout(repository.ToString("D"), workspace.ToString("D"), organization, checkoutName, checkoutName.ToUpperInvariant(), stored);
            // The folder is written the way a database from another source would arrive: no rule has seen it.
            await db.Database.ExecuteSqlAsync($"UPDATE Workspaces SET Folder = {folder} WHERE WorkspaceId = {workspace.ToString("D")}");
        }

        var services = new ServiceCollection();
        services.AddSingleton<IWorkspaceCheckoutFiles, WorkspaceCheckoutFiles>();
        services.AddWorkspacePersistence(path, WorkspaceAccess.Unrestricted);
        return (services.BuildServiceProvider(), workspace, repository);
    }

    private sealed class UnexpectedReader : IRepositoryDiffReader
    {
        public Task<RepositoryChangeList> ListAsync(string checkout, string comparison, string? commit, CancellationToken cancellationToken, string? worktreeId = null) =>
            throw new InvalidOperationException("Git must not run for a checkout path that was not published.");

        public Task<RepositoryCommit[]> CommitsAsync(string checkout, string? query, CancellationToken cancellationToken, string? worktreeId = null) =>
            throw new InvalidOperationException("Git must not run for a checkout path that was not published.");

        public Task<RepositoryPatch> PatchAsync(string checkout, RepositoryChangeList changes, RepositoryChangedFile file, CancellationToken cancellationToken, string? worktreeId = null) =>
            throw new InvalidOperationException("Git must not run for a checkout path that was not published.");
    }
}
