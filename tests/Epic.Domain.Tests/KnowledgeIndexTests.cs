using Epic.Index.Domain;

namespace Epic.Domain.Tests;

/// <summary>
/// Pins the values of an index, the names of its folders, and the identity and metadata of a document.
/// </summary>
[Property("Requirement", "knowledge-index")]
public sealed class KnowledgeIndexTests
{
    private KnowledgeIndex Sut { get; } = CreateIndex();

    /// <summary>
    /// Keeps the values of an index and refuses a second folder with the same name.
    /// </summary>
    [Test]
    public async Task Index_KeepsItsValuesAndNamesEachFolderOnce()
    {
        // Arrange
        var workspaceId = Guid.NewGuid();
        var index = new KnowledgeIndex(workspaceId, "research", "Research", "Reading notes");

        // Act
        Folder folder = index.CreateFolder("Testing reports");

        // Assert
        await Assert.That((index.WorkspaceId, index.ShortKey, index.Title, index.Description))
            .IsEqualTo((workspaceId, "research", "Research", "Reading notes"));
        await Assert.That(folder.Name).IsEqualTo("Testing reports");
        await Assert.That(() => index.CreateFolder("TESTING REPORTS")).ThrowsExactly<IndexConflictException>();
        await Assert.That(index.Folders.Single()).IsSameReferenceAs(folder);
    }

    /// <summary>
    /// Rejects folder names that share the same persisted Unicode key.
    /// </summary>
    [Test]
    public async Task CreateFolder_EquivalentUnicodeName_ThrowsConflict()
    {
        var index = new KnowledgeIndex(new Guid("10000000-0000-0000-0000-000000000010"), "research", "Research", "");
        index.CreateFolder("Sales");

        Func<Folder> act = () => index.CreateFolder("ſales");

        await Assert.That(act).ThrowsExactly<IndexConflictException>();
        await Assert.That(index.Folders.Select(folder => folder.Name)).IsEquivalentTo(new[] { "Sales" });
    }

    [Test]
    public async Task Document_UsesCanonicalIdentityAndRetainsOriginalMetadata()
    {
        // Arrange
        var id = new DocumentId("7k3m9q2d");

        // Act
        var document = MarkdownDocument.Create(id, "A long research report.MD", MarkdownDocument.MaximumSize);

        // Assert
        await Assert.That(document.Id).IsEqualTo(id);
        await Assert.That(document.Id.Value).IsEqualTo("7k3m9q2d");
        await Assert.That(document.OriginalFileName).IsEqualTo("A long research report.MD");
        await Assert.That(document.Title).IsEqualTo("A long research report");
        await Assert.That(document.Description).IsEmpty();
        await Assert.That(document.Size).IsEqualTo(MarkdownDocument.MaximumSize);
        await Assert.That(DocumentId.New().Value).Matches("^[0123456789abcdefghjkmnpqrstvwxyz]{8}$");
    }

    /// <summary>
    /// Rejects short keys outside the index's storage identifier rules.
    /// </summary>
    [Test]
    [Arguments("Research")]
    [Arguments("research/index")]
    [Arguments("abcdefghijklmnopqrstu")]
    [Arguments("con")]
    public async Task Index_RejectsInvalidStorageKeys(string key)
    {
        // Arrange

        // Act
        Func<KnowledgeIndex> act = () => new KnowledgeIndex(Guid.NewGuid(), key, "Research", "");

        // Assert
        await Assert.That(act).ThrowsExactly<IndexRuleException>();
    }

    /// <summary>
    /// Rejects folder names that cannot be used as portable storage names.
    /// </summary>
    [Test]
    [Arguments("..")]
    [Arguments("nested/folder")]
    [Arguments("nested\\folder")]
    [Arguments("Reports.")]
    [Arguments("Reports ")]
    [Arguments("NUL.notes")]
    [Arguments("COM\u00b9")]
    public async Task Folder_RejectsUnsafeStorageNames(string name)
    {
        // Arrange

        // Act
        Func<Folder> act = () => Sut.CreateFolder(name);

        // Assert
        await Assert.That(act).ThrowsExactly<IndexRuleException>();
    }

    /// <summary>
    /// Rejects document identities outside the canonical alphabet and length.
    /// </summary>
    [Test]
    [Arguments("7k3m9q2")]
    [Arguments("7K3M9Q2D")]
    [Arguments("7k3m9q2o")]
    public async Task DocumentId_RejectsNonCanonicalValues(string value)
    {
        // Arrange

        // Act
        Func<DocumentId> act = () => new DocumentId(value);

        // Assert
        await Assert.That(act).ThrowsExactly<IndexRuleException>();
    }

    /// <summary>
    /// Rejects a filename and a size that no document may have.
    /// </summary>
    [Test]
    public async Task Document_RejectsUnsupportedFileMetadata()
    {
        // Arrange
        var id = new DocumentId("7k3m9q2d");

        // Act
        Func<MarkdownDocument> act = () => MarkdownDocument.Create(id, "Report.txt", 0);

        // Assert
        await Assert.That(act).ThrowsExactly<IndexRuleException>();
        await Assert.That(() => MarkdownDocument.Create(id, "../Report.md", 0)).ThrowsExactly<IndexRuleException>();
        await Assert.That(() => MarkdownDocument.Create(id, "Report.md", -1)).ThrowsExactly<ArgumentOutOfRangeException>();
        await Assert.That(() => MarkdownDocument.Create(id, "Report.md", MarkdownDocument.MaximumSize + 1)).ThrowsExactly<ArgumentOutOfRangeException>();
    }

    private static KnowledgeIndex CreateIndex() => new(Guid.NewGuid(), "research", "Research", "");
}
