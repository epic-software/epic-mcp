using Epic.Index;
using Epic.Index.Data.EntityFramework.StoredFormats;
using Epic.Testing;

namespace Epic.ContractTests.StoredFormats;

/// <summary>
/// Pins the stored-format test vectors of the JSON documents that Index rows hold: the names, their order and the form
/// of each value, as <see cref="StoredDocumentContract"/> freezes them.
/// </summary>
/// <remarks>
/// Each vector is written out by hand from the stored format. A write compares the document byte for byte, and a read
/// compares every member with its own literal, so a renamed or reordered member fails a vector and not only a round trip.
/// </remarks>
public sealed class StoredDocumentVectorTests
{
    private const string EmbedsVector = """[{"statementRevisionId":"30000000-0000-0000-0000-0000000000cc","offset":41}]""";

    private const string SourcesVector = """[{"title":"Annual report","publication":"Journal of Pumps","publishedOn":"2026-01-02","locator":"https://example.test/report","documentId":"abcdefgh","passageLocation":"Page 3","exactPassage":"The pump was checked.","retrievedAt":"2026-01-03T04:05:06.789+01:00"}]""";

    // A source as a row keeps it that was written before the optional members existed.
    private const string SourcesWithoutOptionalMembersVector = """[{"title":"Annual report","locator":"https://example.test/report","exactPassage":"The pump was checked.","retrievedAt":"2026-01-03T04:05:06.789+01:00"}]""";

    private const string ReceiptVector = """{"uploadId":"50000000-0000-0000-0000-0000000000dd","destination":{"workspaceId":"40000000-0000-0000-0000-0000000000aa","shortKey":"research"},"documentId":"abcdefgh","folderId":"70000000-0000-0000-0000-0000000000ee","originalFileName":"Evidence.md","size":4294967296}""";

    private const string DestinationVector = """{"workspaceId":"40000000-0000-0000-0000-0000000000aa","shortKey":"research"}""";

    [Test]
    [EpicRequirement("module-data-sql")]
    public async Task Write_PageEmbeds_IsTheStoredVector()
    {
        // Arrange
        DossierEmbedDraft[] embeds = [new(new Guid("30000000-0000-0000-0000-0000000000cc"), 41)];

        // Act
        var actual = StoredDocuments.Write(embeds);

        // Assert
        await Assert.That(actual).IsEqualTo(EmbedsVector);
    }

    [Test]
    [EpicRequirement("module-data-sql")]
    public async Task ReadList_StoredPageEmbeds_HoldsEveryMember()
    {
        // Arrange
        const string Stored = EmbedsVector;

        // Act
        DossierEmbedDraft[] actual = StoredDocuments.ReadList<DossierEmbedDraft>(Stored);

        // Assert
        await Assert.That(actual).IsEquivalentTo([new DossierEmbedDraft(new Guid("30000000-0000-0000-0000-0000000000cc"), 41)],
            CollectionOrdering.Matching);
    }

    [Test]
    [EpicRequirement("module-data-sql")]
    public async Task Write_StatementSourcesWithEveryMember_IsTheStoredVector()
    {
        // Arrange
        SourceReferenceDraft[] sources =
        [
            new("Annual report", "https://example.test/report", "The pump was checked.",
                new DateTimeOffset(2026, 1, 3, 4, 5, 6, 789, TimeSpan.FromHours(1)), "Journal of Pumps", new DateOnly(2026, 1, 2), "Page 3", "abcdefgh")
        ];

        // Act
        var actual = StoredDocuments.Write(sources);

        // Assert
        await Assert.That(actual).IsEqualTo(SourcesVector);
    }

    [Test]
    [EpicRequirement("module-data-sql")]
    public async Task ReadList_StoredStatementSourcesWithEveryMember_HoldsEveryMember()
    {
        // Arrange
        const string Stored = SourcesVector;

        // Act
        SourceReferenceDraft[] actual = StoredDocuments.ReadList<SourceReferenceDraft>(Stored);

        // Assert
        await Assert.That(actual).IsEquivalentTo(
        [
            new SourceReferenceDraft("Annual report", "https://example.test/report", "The pump was checked.",
                new DateTimeOffset(2026, 1, 3, 4, 5, 6, 789, TimeSpan.FromHours(1)), "Journal of Pumps", new DateOnly(2026, 1, 2), "Page 3", "abcdefgh")
        ], CollectionOrdering.Matching);
    }

    [Test]
    [EpicRequirement("module-data-sql")]
    public async Task ReadList_StoredStatementSourcesWithoutOptionalMembers_HoldsNoOptionalMember()
    {
        // Arrange
        const string Stored = SourcesWithoutOptionalMembersVector;

        // Act
        SourceReferenceDraft[] actual = StoredDocuments.ReadList<SourceReferenceDraft>(Stored);

        // Assert
        await Assert.That(actual).IsEquivalentTo(
        [
            new SourceReferenceDraft("Annual report", "https://example.test/report", "The pump was checked.",
                new DateTimeOffset(2026, 1, 3, 4, 5, 6, 789, TimeSpan.FromHours(1)), Publication: null, PublishedOn: null, PassageLocation: null,
                DocumentId: null)
        ], CollectionOrdering.Matching);
    }

    [Test]
    [EpicRequirement("module-data-sql")]
    public async Task Write_UploadReceipt_IsTheStoredVector()
    {
        // Arrange
        var receipt = new UploadReceipt(new Guid("50000000-0000-0000-0000-0000000000dd"),
            new IndexDestination(new Guid("40000000-0000-0000-0000-0000000000aa"), "research"), "abcdefgh",
            new Guid("70000000-0000-0000-0000-0000000000ee"), "Evidence.md", 4294967296);

        // Act
        var actual = StoredDocuments.Write(receipt);

        // Assert
        await Assert.That(actual).IsEqualTo(ReceiptVector);
    }

    [Test]
    [EpicRequirement("module-data-sql")]
    public async Task Read_StoredUploadReceipt_HoldsEveryMember()
    {
        // Arrange
        const string Stored = ReceiptVector;

        // Act
        UploadReceipt actual = StoredDocuments.Read<UploadReceipt>(Stored);

        // Assert
        await Assert.That(actual).IsEqualTo(new UploadReceipt(new Guid("50000000-0000-0000-0000-0000000000dd"),
            new IndexDestination(new Guid("40000000-0000-0000-0000-0000000000aa"), "research"), "abcdefgh",
            new Guid("70000000-0000-0000-0000-0000000000ee"), "Evidence.md", 4294967296));
    }

    [Test]
    [EpicRequirement("module-data-sql")]
    public async Task Write_IndexDestination_IsTheStoredVector()
    {
        // Arrange
        var destination = new IndexDestination(new Guid("40000000-0000-0000-0000-0000000000aa"), "research");

        // Act
        var actual = StoredDocuments.Write(destination);

        // Assert
        await Assert.That(actual).IsEqualTo(DestinationVector);
    }

    [Test]
    [EpicRequirement("module-data-sql")]
    public async Task Read_StoredIndexDestination_HoldsEveryMember()
    {
        // Arrange
        const string Stored = DestinationVector;

        // Act
        IndexDestination actual = StoredDocuments.Read<IndexDestination>(Stored);

        // Assert
        await Assert.That(actual).IsEqualTo(new IndexDestination(new Guid("40000000-0000-0000-0000-0000000000aa"), "research"));
    }
}
