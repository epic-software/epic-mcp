using Epic.Database.Migrations;
using Epic.Infra.Sqlite;
using Epic.Mcp;
using Epic.Modules.Backlog.Composition;
using Epic.Modules.Designer;
using Epic.Modules.Designer.Composition;
using Epic.Modules.Index;
using Epic.Modules.Index.Composition;
using Epic.Modules.Reviews;
using Epic.Modules.Workspace;
using Epic.Testing;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;

namespace Epic.ContractTests;

/// <summary>
/// Verifies that a module with storage works on the database it is created on and on no other.
/// </summary>
/// <remarks>
/// A host hands each module its database path. No test here sets a process variable: the path a module opens is
/// the path its constructor was given.
/// </remarks>
[Property("Requirement", "database-connection-policy")]
public sealed class ModuleDatabaseTests : IDisposable
{
    private readonly TemporaryDirectory _directory = new();

    public void Dispose() => _directory.Dispose();

    [Test]
    [Arguments(IndexModule.ModuleId)]
    [Arguments(DesignerModule.ModuleId)]
    public async Task InitializeAsync_PreparedDatabaseTheModuleIsCreatedOn_Succeeds(string moduleId, CancellationToken cancellationToken)
    {
        // Arrange
        string path = Path.Combine(_directory.Path, "epic.db");
        await TestDatabase.CreateAsync(path, cancellationToken);
        IMcpModule module = Create(moduleId, path);
        await using ServiceProvider services = new ServiceCollection().BuildServiceProvider();

        // Act
        Func<Task> act = () => module.InitializeAsync(services, cancellationToken).AsTask();

        // Assert
        await Assert.That(act).ThrowsNothing();
    }

    /// <summary>
    /// A module that fell back to another database would pass this check on a PC that has one.
    /// </summary>
    [Test]
    [Arguments(IndexModule.ModuleId)]
    [Arguments(DesignerModule.ModuleId)]
    public async Task InitializeAsync_DatabaseThatWasNeverPrepared_FailsAndCreatesNoFile(string moduleId, CancellationToken cancellationToken)
    {
        // Arrange
        string path = Path.Combine(_directory.Path, "never-prepared.db");
        IMcpModule module = Create(moduleId, path);
        await using ServiceProvider services = new ServiceCollection().BuildServiceProvider();

        // Act
        Func<Task> act = () => module.InitializeAsync(services, cancellationToken).AsTask();

        // Assert
        await Assert.That(act).ThrowsExactly<SqliteSchemaException>();
        await Assert.That(File.Exists(path)).IsFalse();
    }

    /// <summary>
    /// The actor columns alone leave dossier paging without its workspace and index key lookup.
    /// </summary>
    [Test]
    [EpicRequirement("index-module")]
    public async Task InitializeAsync_IndexAfterRecordWhoWrote_RequiresDossierPagingMigration(CancellationToken cancellationToken)
    {
        string path = Path.Combine(_directory.Path, "epic.db");
        await TestDatabase.CreateAsync(path, cancellationToken);
        await using (EpicDbContext db = EpicDbContextFactory.Create(path))
        {
            await db.GetService<IMigrator>().MigrateAsync("RecordWhoWrote", cancellationToken);
        }

        IndexModule module = LocalIndexModule.Create(path);
        await using ServiceProvider services = new ServiceCollection().BuildServiceProvider();
        Func<Task> start = () => module.InitializeAsync(services, cancellationToken).AsTask();

        await Assert.That(start).ThrowsExactly<SqliteSchemaException>();
        await EpicDatabaseMigrator.ApplyAsync(path, cancellationToken);
        await Assert.That(start).ThrowsNothing();
    }

    [Test]
    [Arguments("")]
    [Arguments("   ")]
    [Arguments("relative.db")]
    public async Task Constructor_PathThatNamesNoDatabase_IsRefusedByEveryModuleWithStorage(string path)
    {
        // Arrange
        Action[] constructors =
        [
            () => _ = new WorkspaceModule(path),
            () => _ = LocalIndexModule.Create(path),
            () => _ = new ReviewsModule(path),
            () => _ = LocalDesignerModule.Create(path),
            () => _ = LocalBacklogModule.Create(path, LocalDesignerModule.AddCatalogue)
        ];

        // Act and assert
        foreach (Action act in constructors)
        {
            await Assert.That(act).ThrowsExactly<ArgumentException>();
        }
    }

    private static IMcpModule Create(string moduleId, string path) => moduleId switch
    {
        IndexModule.ModuleId => LocalIndexModule.Create(path),
        DesignerModule.ModuleId => LocalDesignerModule.Create(path),
        _ => throw new ArgumentOutOfRangeException(nameof(moduleId), moduleId, "No module with storage has this ID.")
    };
}
