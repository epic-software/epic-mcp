using Epic.Index.Domain;
using Epic.Primitives;

namespace Epic.Domain.Tests;

/// <summary>
/// Pins Knowledge Index admission and aggregate ownership with in-memory domain objects.
/// </summary>
[Property("Requirement", "knowledge-index")]
public sealed class KnowledgeIndexTests
{
    private KnowledgeIndex Sut { get; } = CreateIndex();

    /// <summary>
    /// Verifies folder and dossier membership across the index aggregate.
    /// </summary>
    [Test]
    public async Task Index_OwnsFlatFoldersAndRegistersDossiers()
    {
        // Arrange
        var workspaceId = Guid.NewGuid();
        var index = new KnowledgeIndex(workspaceId, "research", "Research", "Reading notes");
        Folder folder = index.CreateFolder("Testing reports");

        // Act
        Dossier dossier = index.CreateDossier("Test quality", "", "  Check status codes.  ");

        // Assert
        await Assert.That(index.WorkspaceId).IsEqualTo(workspaceId);
        await Assert.That(index.ShortKey).IsEqualTo("research");
        await Assert.That(index.Title).IsEqualTo("Research");
        await Assert.That(index.Description).IsEqualTo("Reading notes");
        await Assert.That(index.Folders.Single()).IsSameReferenceAs(folder);
        await Assert.That(folder.Name).IsEqualTo("Testing reports");
        await Assert.That(index.DossierIds.Single()).IsEqualTo(dossier.Id);
        await Assert.That(dossier.ExecutiveSummary).IsEqualTo("Check status codes.");
        await Assert.That(() => index.CreateDossier("Incomplete", "", " ")).ThrowsExactly<InputRuleException>();
        await Assert.That(() => dossier.Edit("Incomplete", "", " ")).ThrowsExactly<InputRuleException>();
        await Assert.That(() => index.CreateFolder("TESTING REPORTS")).ThrowsExactly<IndexConflictException>();
        await Assert.That(index.Folders).HasSingleItem();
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

    /// <summary>
    /// Rejects a document in the same folder when its filename shares the persisted Unicode key.
    /// </summary>
    [Test]
    public async Task RegisterDocument_EquivalentUnicodeFilename_ThrowsConflict()
    {
        var index = new KnowledgeIndex(new Guid("10000000-0000-0000-0000-000000000010"), "research", "Research", "");
        Folder folder = index.CreateFolder("Sales");
        index.RegisterDocument(folder.Id, new DocumentId("7k3m9q2d"), "Sales.md", 8);

        Func<MarkdownDocument> act = () => index.RegisterDocument(folder.Id, new DocumentId("7k3m9q2e"), "ſales.md", 8);

        await Assert.That(act).ThrowsExactly<IndexConflictException>();
        await Assert.That(folder.Documents.Select(document => document.OriginalFileName)).IsEquivalentTo(new[] { "Sales.md" });
    }

    [Test]
    public async Task Document_UsesCanonicalIdentityAndRetainsOriginalMetadata()
    {
        // Arrange
        KnowledgeIndex index = Sut;
        Folder folder = index.CreateFolder("Reports");
        var id = new DocumentId("7k3m9q2d");

        MarkdownDocument document = index.RegisterDocument(folder.Id, id, "A long research report.MD", MarkdownDocument.MaximumSize);

        // Act
        MarkdownDocument actual = folder.Documents.Single();

        // Assert
        await Assert.That(actual).IsSameReferenceAs(document);
        await Assert.That(document.Id).IsEqualTo(id);
        await Assert.That(document.Id.Value).IsEqualTo("7k3m9q2d");
        await Assert.That(document.OriginalFileName).IsEqualTo("A long research report.MD");
        await Assert.That(document.Title).IsEqualTo("A long research report");
        await Assert.That(document.Description).IsEmpty();
        await Assert.That(document.Size).IsEqualTo(MarkdownDocument.MaximumSize);
        await Assert.That(DocumentId.New().Value).Matches("^[0123456789abcdefghjkmnpqrstvwxyz]{8}$");
    }

    /// <summary>
    /// Rejects registration outside the index and enforces document identity and filename uniqueness.
    /// </summary>
    [Test]
    public async Task Registration_EnforcesFolderMembershipAndBothUniquenessScopes()
    {
        // Arrange
        KnowledgeIndex index = Sut;
        Folder first = index.CreateFolder("One");
        Folder second = index.CreateFolder("Two");
        Folder foreign = CreateIndex().CreateFolder("Other");
        var id = new DocumentId("7k3m9q2d");
        var otherId = new DocumentId("7k3m9q2e");

        index.RegisterDocument(first.Id, id, "Report.md", 0);

        // Act
        Func<MarkdownDocument> act = () => index.RegisterDocument(foreign.Id, otherId, "Report.md", 0);

        // Assert
        await Assert.That(act).ThrowsExactly<InputRuleException>();
        await Assert.That(() => index.RegisterDocument(second.Id, id, "Other.md", 0)).ThrowsExactly<IndexConflictException>();
        await Assert.That(() => index.RegisterDocument(first.Id, otherId, "REPORT.MD", 0)).ThrowsExactly<IndexConflictException>();
        MarkdownDocument document = index.RegisterDocument(second.Id, otherId, "Report.md", 0, "New title", "New description");

        await Assert.That(document.Title).IsEqualTo("New title");
        await Assert.That(document.Description).IsEqualTo("New description");
        await Assert.That(first.Documents).HasSingleItem();
        await Assert.That(second.Documents.Single()).IsSameReferenceAs(document);
        await Assert.That(foreign.Documents).IsEmpty();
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
        await Assert.That(act).ThrowsExactly<InputRuleException>();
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
        await Assert.That(act).ThrowsExactly<InputRuleException>();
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
        await Assert.That(act).ThrowsExactly<InputRuleException>();
    }

    /// <summary>
    /// Preserves folder membership after an upload with invalid file metadata.
    /// </summary>
    [Test]
    public async Task Registration_RejectsUnsupportedFileMetadataBeforeChangingTheFolder()
    {
        // Arrange
        KnowledgeIndex index = Sut;
        Folder folder = index.CreateFolder("Reports");
        var id = new DocumentId("7k3m9q2d");

        // Act
        Func<MarkdownDocument> act = () => index.RegisterDocument(folder.Id, id, "Report.txt", 0);

        // Assert
        await Assert.That(act).ThrowsExactly<InputRuleException>();
        await Assert.That(() => index.RegisterDocument(folder.Id, id, "../Report.md", 0)).ThrowsExactly<InputRuleException>();
        await Assert.That(() => index.RegisterDocument(folder.Id, id, "Report.md", -1)).ThrowsExactly<ArgumentOutOfRangeException>();
        await Assert.That(() =>
            index.RegisterDocument(folder.Id, id, "Report.md", MarkdownDocument.MaximumSize + 1)).ThrowsExactly<ArgumentOutOfRangeException>();
        await Assert.That(folder.Documents).IsEmpty();
    }

    private static KnowledgeIndex CreateIndex() => new(Guid.NewGuid(), "research", "Research", "");
}
