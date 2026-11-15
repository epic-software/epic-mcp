using Epic.Index.Domain;
using Xunit;

namespace Epic.Domain.Tests;

[Trait("Requirement", "knowledge-index")]
public sealed class KnowledgeIndexTests
{
    [Fact]
    public void Index_OwnsFlatFoldersAndRegistersDossiers()
    {
        var workspaceId = Guid.NewGuid();
        var index = new KnowledgeIndex(workspaceId, "research", "Research", "Reading notes");
        Folder folder = index.CreateFolder("Testing reports");
        Dossier dossier = index.CreateDossier("Test quality", "", "  Check status codes.  ");

        Assert.Equal(workspaceId, index.WorkspaceId);
        Assert.Equal("research", index.ShortKey);
        Assert.Equal("Research", index.Title);
        Assert.Equal("Reading notes", index.Description);
        Assert.Same(folder, Assert.Single(index.Folders));
        Assert.Equal("Testing reports", folder.Name);
        Assert.Equal(dossier.Id, Assert.Single(index.DossierIds));
        Assert.Equal("Check status codes.", dossier.ExecutiveSummary);
        Assert.Throws<ArgumentException>(() => index.CreateDossier("Incomplete", "", " "));
        Assert.Throws<ArgumentException>(() => dossier.Edit("Incomplete", "", " "));
        Assert.Throws<IndexConflictException>(() => index.CreateFolder("TESTING REPORTS"));
        Assert.Single(index.Folders);
    }

    [Fact]
    public void Document_UsesCanonicalIdentityAndRetainsOriginalMetadata()
    {
        KnowledgeIndex index = CreateIndex();
        Folder folder = index.CreateFolder("Reports");
        var id = new DocumentId("7k3m9q2d");

        MarkdownDocument document = index.RegisterDocument(folder.Id, id, "A long research report.MD", MarkdownDocument.MaximumSize);

        Assert.Same(document, Assert.Single(folder.Documents));
        Assert.Equal(id, document.Id);
        Assert.Equal("7k3m9q2d", document.Id.Value);
        Assert.Equal("A long research report.MD", document.OriginalFileName);
        Assert.Equal("A long research report", document.Title);
        Assert.Empty(document.Description);
        Assert.Equal(MarkdownDocument.MaximumSize, document.Size);
        Assert.Matches("^[0123456789abcdefghjkmnpqrstvwxyz]{8}$", DocumentId.New().Value);
    }

    [Fact]
    public void Registration_EnforcesFolderMembershipAndBothUniquenessScopes()
    {
        KnowledgeIndex index = CreateIndex();
        Folder first = index.CreateFolder("One");
        Folder second = index.CreateFolder("Two");
        Folder foreign = CreateIndex().CreateFolder("Other");
        var id = new DocumentId("7k3m9q2d");
        var otherId = new DocumentId("7k3m9q2e");

        index.RegisterDocument(first.Id, id, "Report.md", 0);
        Assert.Throws<ArgumentException>(() => index.RegisterDocument(foreign.Id, otherId, "Report.md", 0));
        Assert.Throws<IndexConflictException>(() => index.RegisterDocument(second.Id, id, "Other.md", 0));
        Assert.Throws<IndexConflictException>(() => index.RegisterDocument(first.Id, otherId, "REPORT.MD", 0));
        MarkdownDocument document = index.RegisterDocument(second.Id, otherId, "Report.md", 0, "New title", "New description");

        Assert.Equal("New title", document.Title);
        Assert.Equal("New description", document.Description);
        Assert.Single(first.Documents);
        Assert.Same(document, Assert.Single(second.Documents));
        Assert.Empty(foreign.Documents);
    }

    [Theory]
    [InlineData("Research")]
    [InlineData("research/index")]
    [InlineData("abcdefghijklmnopqrstu")]
    [InlineData("con")]
    public void Index_RejectsInvalidStorageKeys(string key) =>
        Assert.Throws<ArgumentException>(() => new KnowledgeIndex(Guid.NewGuid(), key, "Research", ""));

    [Theory]
    [InlineData("..")]
    [InlineData("nested/folder")]
    [InlineData("nested\\folder")]
    [InlineData("Reports.")]
    [InlineData("Reports ")]
    [InlineData("NUL.notes")]
    [InlineData("COM\u00b9")]
    public void Folder_RejectsUnsafeStorageNames(string name) =>
        Assert.Throws<ArgumentException>(() => CreateIndex().CreateFolder(name));

    [Theory]
    [InlineData("7k3m9q2")]
    [InlineData("7K3M9Q2D")]
    [InlineData("7k3m9q2o")]
    public void DocumentId_RejectsNonCanonicalValues(string value) =>
        Assert.Throws<ArgumentException>(() => new DocumentId(value));

    [Fact]
    public void Registration_RejectsUnsupportedFileMetadataBeforeChangingTheFolder()
    {
        KnowledgeIndex index = CreateIndex();
        Folder folder = index.CreateFolder("Reports");
        var id = new DocumentId("7k3m9q2d");

        Assert.Throws<ArgumentException>(() => index.RegisterDocument(folder.Id, id, "Report.txt", 0));
        Assert.Throws<ArgumentException>(() => index.RegisterDocument(folder.Id, id, "../Report.md", 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => index.RegisterDocument(folder.Id, id, "Report.md", -1));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            index.RegisterDocument(folder.Id, id, "Report.md", MarkdownDocument.MaximumSize + 1));
        Assert.Empty(folder.Documents);
    }

    private static KnowledgeIndex CreateIndex() => new(Guid.NewGuid(), "research", "Research", "");
}
