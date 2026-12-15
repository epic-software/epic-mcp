using System.Reflection;
using Microsoft.EntityFrameworkCore;

namespace Epic.Architecture.Tests;

/// <summary>
/// Keeps the Entity Framework storage of the indexes free of every database provider, so the storage for another
/// database can be built on it, and keeps the SQLite adapter on that library for the tables of the indexes.
/// </summary>
[Property("Requirement", "assembly-boundaries")]
public sealed class IndexEntityFrameworkLibraryTests
{
    private const string Library = "Epic.Index.Data.EntityFramework";

    private const string SqliteAdapter = "Epic.Index.Data.Sql";

    private static Assembly Sut => System.Reflection.Assembly.Load(Library);

    /// <summary>
    /// Requires that the library references the Index application and its domain as its only projects, and no
    /// database provider, no SQLite infrastructure and no adapter or module of the Index.
    /// </summary>
    [Test]
    public async Task Library_ReferencesNoDatabaseProviderAndNoAdapter()
    {
        // Arrange
        Assembly library = Sut;

        // Act
        string[] references = [.. library.GetReferencedAssemblies().Select(reference => reference.Name!).Order(StringComparer.Ordinal)];

        // Assert
        await Assert.That(references.Where(reference => reference.StartsWith("Epic.", StringComparison.Ordinal))).IsEquivalentTo(["Epic.Index", "Epic.Index.Domain"], CollectionOrdering.Matching);
        await Assert.That(references).DoesNotContain(reference => reference is "Microsoft.EntityFrameworkCore.Sqlite"
            or "Microsoft.Data.Sqlite" or "Microsoft.EntityFrameworkCore.SqlServer" or "Npgsql.EntityFrameworkCore.PostgreSQL"
            or "Epic.Infra.Sqlite" or SqliteAdapter or "Epic.Index.Data.Remote" or "Epic.Modules.Index");
    }

    /// <summary>
    /// Requires that the SQLite adapter reaches the tables of the indexes through the library: it references the
    /// library and configures no row of it, only the row of its own publish receipts.
    /// </summary>
    [Test]
    public async Task SqliteAdapter_ConfiguresOnlyItsOwnRowsAndTakesTheIndexTablesFromTheLibrary()
    {
        // Arrange
        var adapter = System.Reflection.Assembly.Load(SqliteAdapter);

        // Act
        Type[] configurations = [.. adapter.GetTypes()
            .Where(type => type.GetInterfaces().Any(contract => contract.IsGenericType && contract.GetGenericTypeDefinition() == typeof(IEntityTypeConfiguration<>)))
            .OrderBy(type => type.Name, StringComparer.Ordinal)];
        Type[] configuredRows = [.. configurations
            .SelectMany(type => type.GetInterfaces())
            .Where(contract => contract.IsGenericType && contract.GetGenericTypeDefinition() == typeof(IEntityTypeConfiguration<>))
            .Select(contract => contract.GetGenericArguments()[0])];

        // Assert
        await Assert.That(adapter.GetReferencedAssemblies().Select(reference => reference.Name!)).Contains(Library);
        await Assert.That(configurations.Select(type => type.Name)).IsEquivalentTo(["IndexPublishReceiptConfiguration"], CollectionOrdering.Matching);
        await Assert.That(configuredRows.Select(row => row.Assembly.GetName().Name!)).IsEquivalentTo([SqliteAdapter], CollectionOrdering.Matching);
    }

    /// <summary>
    /// Requires that the library publishes operations, the base context, the model and the names of the index of the
    /// owners of pages, which a storage recognises in the errors of its database, and keeps its rows, their
    /// configurations, row mappers and stored formats internal.
    /// </summary>
    [Test]
    public async Task Library_PublishesOperationsAndNotRows()
    {
        // Arrange
        Assembly library = Sut;

        // Act
        string[] exported = [.. library.GetExportedTypes().Select(type => type.Name).Order(StringComparer.Ordinal)];

        // Assert
        await Assert.That(exported).IsEquivalentTo(
        [
            "DocumentPayloadTable",
            "DocumentRepository",
            "FolderRepository",
            "IndexDataContext",
            "IndexRepository",
            "IndexSession",
            "IndexStorageModel",
            "PageOwnerIndex",
            "SummaryRequest",
            "SummaryRequestStore",
        ], CollectionOrdering.Matching);
    }
}
