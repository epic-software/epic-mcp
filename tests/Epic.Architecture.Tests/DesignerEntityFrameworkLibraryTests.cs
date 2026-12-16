using System.Reflection;
using Microsoft.EntityFrameworkCore;

namespace Epic.Architecture.Tests;

/// <summary>
/// Keeps the Entity Framework storage of Designer free of every database provider, so the storage for another
/// database can be built on it, and keeps the SQLite adapter on that library for the tables of Designer.
/// </summary>
[Property("Requirement", "assembly-boundaries")]
public sealed class DesignerEntityFrameworkLibraryTests
{
    private const string Library = "Epic.Designer.Data.EntityFramework";

    private const string SqliteAdapter = "Epic.Designer.Data.Sql";

    private static Assembly Sut => System.Reflection.Assembly.Load(Library);

    /// <summary>
    /// Requires that the library references the Designer application, its domain and its contracts as its only
    /// projects, and no database provider, no SQLite infrastructure and no adapter or module of Designer.
    /// </summary>
    [Test]
    public async Task Library_ReferencesNoDatabaseProviderAndNoAdapter()
    {
        // Arrange
        Assembly library = Sut;

        // Act
        string[] references = [.. library.GetReferencedAssemblies().Select(reference => reference.Name!).Order(StringComparer.Ordinal)];

        // Assert
        await Assert.That(references.Where(reference => reference.StartsWith("Epic.", StringComparison.Ordinal)))
            .IsEquivalentTo(["Epic.Designer", "Epic.Designer.Contracts", "Epic.Designer.Domain"], CollectionOrdering.Matching);
        await Assert.That(references).DoesNotContain(reference => reference is "Microsoft.EntityFrameworkCore.Sqlite"
            or "Microsoft.Data.Sqlite" or "Microsoft.EntityFrameworkCore.SqlServer" or "Npgsql.EntityFrameworkCore.PostgreSQL"
            or "Epic.Infra.Sqlite" or SqliteAdapter or "Epic.Modules.Designer" or "Epic.Modules.Designer.Composition");
    }

    /// <summary>
    /// Requires that the SQLite adapter takes the tables of Designer from the library: it references the library and
    /// has no configuration of a table of its own.
    /// </summary>
    [Test]
    public async Task SqliteAdapter_TakesTheDesignerTablesFromTheLibrary()
    {
        // Arrange
        var adapter = System.Reflection.Assembly.Load(SqliteAdapter);

        // Act
        Type[] configurations = [.. adapter.GetTypes()
            .Where(type => type.GetInterfaces().Any(contract => contract.IsGenericType && contract.GetGenericTypeDefinition() == typeof(IEntityTypeConfiguration<>)))];

        // Assert
        await Assert.That(adapter.GetReferencedAssemblies().Select(reference => reference.Name!)).Contains(Library);
        await Assert.That(configurations).IsEmpty();
    }

    /// <summary>
    /// Requires that the library publishes the model and the sessions that serve the ports of Designer, and keeps its
    /// rows, their configurations, row mappers and stored formats internal.
    /// </summary>
    [Test]
    public async Task Library_PublishesModelAndSessionsAndNotRows()
    {
        // Arrange
        Assembly library = Sut;

        // Act
        string[] exported = [.. library.GetExportedTypes().Select(type => type.Name).Order(StringComparer.Ordinal)];

        // Assert
        await Assert.That(exported).IsEquivalentTo(
        [
            "DesignerDefinitionsSession",
            "DesignerEvidenceSession",
            "DesignerProcessesSession",
            "DesignerRequirementsSession",
            "DesignerSourcesSession",
            "DesignerStorageModel",
            "DesignerTraceSession",
            "DesignerWorkItemSession",
        ], CollectionOrdering.Matching);
    }
}
