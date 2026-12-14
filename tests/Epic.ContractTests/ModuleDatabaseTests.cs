using Epic.Infra.Sqlite;
using Epic.Mcp;
using Epic.Modules.Designer;
using Epic.Modules.Index;
using Epic.Modules.Index.Composition;
using Epic.Modules.Reviews;
using Epic.Modules.Workspace;
using Epic.Testing;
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
            () => _ = new DesignerModule(path)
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
        DesignerModule.ModuleId => new DesignerModule(path),
        _ => throw new ArgumentOutOfRangeException(nameof(moduleId), moduleId, "No module with storage has this ID.")
    };
}
