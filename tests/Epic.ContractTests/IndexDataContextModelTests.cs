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
    [Arguments(false, false)]
    [Arguments(false, true)]
    [Arguments(true, false)]
    [Arguments(true, true)]
    public async Task Model_OnlyConfiguredOptionalTablesAreDiscovered(bool payloads, bool summaries)
    {
        // Arrange
        using var context = new StorageContext(payloads, summaries);

        // Act
        IModel model = context.Model;

        // Assert
        await Assert.That(model.GetEntityTypes().Count()).IsEqualTo(11 + (payloads ? 1 : 0) + (summaries ? 1 : 0));
        await Assert.That(model.FindEntityType(Rows + "IndexDocumentPayloadRow") is not null).IsEqualTo(payloads);
        await Assert.That(model.FindEntityType(Rows + "IndexSummaryRequestRow") is not null).IsEqualTo(summaries);
    }

    /// <summary>
    /// Each option pair needs its own model instead of the model EF caches by context type.
    /// </summary>
    private sealed class StorageContext(bool payloads, bool summaries) : IndexDataContext(new DbContextOptionsBuilder<StorageContext>()
        .UseSqlite("Data Source=:memory:").EnableServiceProviderCaching(false).Options)
    {
        /// <inheritdoc/>
        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            IndexStorageModel.Configure(modelBuilder);
            if (payloads)
            {
                IndexStorageModel.ConfigureDocumentPayloads(modelBuilder);
            }

            if (summaries)
            {
                IndexStorageModel.ConfigureSummaryRequests(modelBuilder);
            }

            modelBuilder.HasDbFunction(() => TimestampStorageClass(default)).HasName("typeof").IsBuiltIn();
            IndexStorageModel.CompareTextWithEquals(modelBuilder);
        }
    }
}
