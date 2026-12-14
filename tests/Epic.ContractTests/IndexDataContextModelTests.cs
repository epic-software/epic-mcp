using Epic.Index.Data.EntityFramework;
using Epic.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;

namespace Epic.ContractTests;

/// <summary>
/// Pins that a storage of the indexes may leave out the optional tables of <see cref="IndexStorageModel"/>.
/// </summary>
public sealed class IndexDataContextModelTests
{
    private const string Rows = "Epic.Index.Data.EntityFramework.Rows.";

    [Test]
    [EpicRequirement("index-module")]
    public async Task Model_StorageWithOnlyTheCommonTables_HasTheElevenCommonEntityTypes()
    {
        // Arrange
        using var context = new CommonTablesContext();

        // Act
        IModel model = context.Model;

        // Assert
        await Assert.That(model.GetEntityTypes().Count()).IsEqualTo(11);
        await Assert.That(model.FindEntityType(Rows + "IndexDocumentPayloadRow")).IsNull();
        await Assert.That(model.FindEntityType(Rows + "IndexSummaryRequestRow")).IsNull();
    }

    /// <summary>
    /// A storage whose model has only the tables of <see cref="IndexStorageModel.Configure"/> and the functions a
    /// storage must map.
    /// </summary>
    private sealed class CommonTablesContext() : IndexDataContext(new DbContextOptionsBuilder<CommonTablesContext>()
        .UseSqlite("Data Source=:memory:").Options)
    {
        /// <inheritdoc/>
        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            IndexStorageModel.Configure(modelBuilder);
            modelBuilder.HasDbFunction(() => TimestampStorageClass(default)).HasName("typeof").IsBuiltIn();
            IndexStorageModel.CompareTextWithEquals(modelBuilder);
        }
    }
}
