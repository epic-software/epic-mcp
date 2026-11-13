using System.Runtime.CompilerServices;
using Epic.Index.Domain;
using Xunit;

namespace Epic.Domain.Tests;

[Trait("Requirement", "index-domain")]
[Trait("Requirement", "knowledge-index")]
public sealed class IndexAdmissionTests
{
    private static readonly DateTimeOffset CapturedAt = new(2026, 11, 3, 9, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Domain_GrantsNoFriendAccess() =>
        Assert.Empty(typeof(Dossier).Assembly.GetCustomAttributes(typeof(InternalsVisibleToAttribute), false));

    [Theory]
    [InlineData("dossierId")]
    [InlineData("statementId")]
    [InlineData("revisionId")]
    public void StatementRevision_RejectsEmptyIdentitiesAtConstruction(string field)
    {
        ArgumentException error = Assert.Throws<ArgumentException>(() => new StatementRevision(
            field == "dossierId" ? Guid.Empty : Guid.NewGuid(),
            field == "statementId" ? Guid.Empty : Guid.NewGuid(), "Claim", [], CapturedAt,
            field == "revisionId" ? Guid.Empty : Guid.NewGuid()));
        Assert.Equal(field, error.ParamName);
    }

    [Fact]
    public void Dossier_RejectsNullSummaryWithThePublicParameterName()
    {
        Dossier dossier = Dossier.Create(Guid.NewGuid(), "Dossier", "", "Summary");
        Assert.Equal("executiveSummary", Assert.Throws<ArgumentNullException>(() =>
            dossier.Edit("Dossier", "", null!)).ParamName);
        Assert.Equal("executiveSummary", Assert.Throws<ArgumentNullException>(() =>
            Dossier.Create(Guid.NewGuid(), "Dossier", "", null!)).ParamName);
        Assert.Contains("executive summary is required", Assert.Throws<ArgumentException>(() =>
            dossier.Edit("Dossier", "", " ")).Message);
    }

    [Fact]
    public void CountingRecordings_RejectsNullSequencesAndEntries()
    {
        Dossier dossier = Dossier.Create(Guid.NewGuid(), "Dossier", "", "Summary");
        Assert.Equal("recordings", Assert.Throws<ArgumentNullException>(() => dossier.CountRecordings(null!)).ParamName);
        Assert.Equal("recordings", Assert.Throws<ArgumentException>(() => dossier.CountRecordings([null!])).ParamName);
    }

    [Fact]
    public void SourceReference_RetainsTheValidatedIdentityAndExactPassage()
    {
        var identity = new DocumentId("abcdefgh");
        var source = new SourceReference("Report", "report.md", "  Exact\r\n", CapturedAt, documentId: identity);
        Assert.Same(identity, source.DocumentId);
        Assert.Equal("  Exact\r\n", source.ExactPassage);
    }

    [Fact]
    public void Composition_FreezesEvidenceNavigationAndCanonicalSourceOrder()
    {
        Dossier dossier = Dossier.Create(Guid.NewGuid(), "Dossier", "", "  Summary  ");
        DocumentId[] sourceIds = [new("abcdefgj"), new("abcdefgh")];
        var source = new SourceReference("Report", "report.md", "Passage", CapturedAt, documentId: sourceIds[0]);
        StatementRevision[] statements = [new(dossier.Id, Guid.NewGuid(), "Claim", [source], CapturedAt)];
        StatementPlacement[] placements = [new(statements[0].RevisionId, 0)];
        var main = new DossierPage(Guid.NewGuid(), " Main ", "A\r\nB\nC\r", placements);
        var child = new DossierPage(Guid.NewGuid(), " Child ", "");
        DossierPageLink[] links = [new(child, " Read next ", main.Id)];
        Guid revisionId = Guid.NewGuid();
        DossierRevision saved = dossier.Compose(revisionId, null, main, links, sourceIds, statements, CapturedAt);
        placements[0] = new(Guid.NewGuid(), 0);
        links[0] = new(new DossierPage(Guid.NewGuid(), "Replacement", ""));
        statements[0] = new(dossier.Id, Guid.NewGuid(), "Replacement", [], CapturedAt);
        sourceIds[0] = new("abcdefgk");

        Assert.Equal(revisionId, saved.RevisionId);
        Assert.Equal(CapturedAt, saved.CreatedAt);
        Assert.Equal("Summary", saved.Dossier.ExecutiveSummary);
        Assert.Equal("Main", saved.MainPage.Title);
        Assert.Equal("A\r\nB\nC\r", saved.MainPage.Content);
        Assert.Equal(new[] { "abcdefgh", "abcdefgj" }, saved.SourceIds.Select(id => id.Value));
        DossierPageLink link = Assert.Single(saved.Subpages);
        Assert.Equal(child.Id, link.Page.Id);
        Assert.Equal("Read next", link.WhenToRead);
        Assert.Null(link.ParentPageId);
        Assert.Equal(Assert.Single(saved.Statements).RevisionId, Assert.Single(saved.MainPage.StatementEmbeds).RevisionId);
    }

    [Theory]
    [InlineData("revision")]
    [InlineData("baseline")]
    [InlineData("duplicatePage")]
    [InlineData("duplicateStatement")]
    [InlineData("foreignStatement")]
    [InlineData("missingStatement")]
    [InlineData("unusedStatement")]
    [InlineData("duplicateSource")]
    [InlineData("unattachedSource")]
    [InlineData("nullLink")]
    [InlineData("nullStatement")]
    [InlineData("nullSource")]
    public void Composition_RejectsInconsistentMembership(string defect)
    {
        Dossier dossier = Dossier.Create(Guid.NewGuid(), "Dossier", "", "Summary");
        var sourceId = new DocumentId("abcdefgh");
        var source = new SourceReference("Report", "report.md", "Passage", CapturedAt, documentId: sourceId);
        var statement = new StatementRevision(defect == "foreignStatement" ? Guid.NewGuid() : dossier.Id,
            Guid.NewGuid(), "Claim", [source], CapturedAt);
        var main = new DossierPage(Guid.NewGuid(), "Main", "", defect == "unusedStatement" ? [] :
            [new StatementPlacement(defect == "missingStatement" ? Guid.NewGuid() : statement.RevisionId, 0)]);
        DossierPageLink[] links = defect switch
        {
            "duplicatePage" => [new(main)],
            "nullLink" => [null!],
            _ => []
        };
        StatementRevision[] statements = defect switch
        {
            "duplicateStatement" => [statement, statement],
            "nullStatement" => [null!],
            _ => [statement]
        };
        DocumentId[] sources = defect switch
        {
            "duplicateSource" => [sourceId, sourceId],
            "unattachedSource" => [],
            "nullSource" => [null!],
            _ => [sourceId]
        };
        Assert.Throws<ArgumentException>(() => dossier.Compose(
            defect == "revision" ? Guid.Empty : Guid.NewGuid(),
            defect == "baseline" ? Guid.Empty : null, main, links, sources, statements, CapturedAt));
    }

    [Theory]
    [InlineData("missing")]
    [InlineData("self")]
    [InlineData("cycle")]
    public void Composition_RejectsInvalidParentMaps(string defect)
    {
        Dossier dossier = Dossier.Create(Guid.NewGuid(), "Dossier", "", "Summary");
        var main = new DossierPage(Guid.NewGuid(), "Main", "");
        var first = new DossierPage(Guid.NewGuid(), "First", "");
        var second = new DossierPage(Guid.NewGuid(), "Second", "");
        Guid parent = defect == "missing" ? Guid.NewGuid() : defect == "self" ? first.Id : second.Id;
        DossierPageLink[] links = [new(first, parentPageId: parent), new(second, parentPageId: first.Id)];
        Assert.Throws<ArgumentException>(() => dossier.Compose(Guid.NewGuid(), null, main, links, [], [], CapturedAt));
    }

    [Theory]
    [InlineData("abc", 4)]
    [InlineData("a\r\nb", 2)]
    [InlineData("\uD83D\uDE00", 1)]
    public void PageAdmission_UsesTheRecordingMarkdownBoundaryRules(string content, int offset) =>
        Assert.Throws<ArgumentException>(() => new DossierPage(Guid.NewGuid(), "Page", content,
            [new StatementPlacement(Guid.NewGuid(), offset)]));

    [Fact]
    public void Restoration_PreservesMembershipWithoutSharingMutableFolders()
    {
        var original = new KnowledgeIndex(Guid.NewGuid(), "research", "Research", "");
        Folder folder = original.CreateFolder("Reports");
        Dossier dossier = original.CreateDossier("Dossier", "", "Summary");
        MarkdownDocument document = original.RegisterDocument(folder.Id, new("abcdefgh"), "Report.md", 0);
        KnowledgeIndex restored = KnowledgeIndex.Restore(original.WorkspaceId, original.ShortKey, original.Title,
            original.Description, original.Folders, original.DossierIds);

        Assert.Equal(folder.Id, Assert.Single(restored.Folders).Id);
        Assert.Equal(document.Id, Assert.Single(Assert.Single(restored.Folders).Documents).Id);
        Assert.Equal(dossier.Id, Assert.Single(restored.DossierIds));
        Assert.Throws<InvalidOperationException>(() => restored.CreateFolder("REPORTS"));
        Assert.Null(restored.TryRegisterDocument(folder.Id, document.Id, "Other.md", 0));
        Assert.Contains("Choose a folder", Assert.Throws<ArgumentException>(() =>
            restored.RegisterDocument(Guid.NewGuid(), new("abcdefgj"), "Other.md", 0)).Message);
        Assert.Throws<InvalidOperationException>(() => restored.RegisterDocument(folder.Id, new("abcdefgj"), "REPORT.MD", 0));
        restored.RegisterDocument(folder.Id, new("abcdefgj"), "Other.md", 0);
        Assert.Single(folder.Documents);
        Assert.Equal(2, Assert.Single(restored.Folders).Documents.Count);
    }

    [Theory]
    [InlineData("folderId")]
    [InlineData("folderName")]
    [InlineData("documentId")]
    [InlineData("dossierId")]
    [InlineData("emptyDossierId")]
    public void Restoration_RejectsInconsistentRetainedMembership(string defect)
    {
        Guid firstId = Guid.NewGuid();
        MarkdownDocument document = MarkdownDocument.Create(new("abcdefgh"), "Report.md", 0);
        Folder[] folders =
        [
            Folder.Restore(firstId, "Reports", [document]),
            Folder.Restore(defect == "folderId" ? firstId : Guid.NewGuid(),
                defect == "folderName" ? "REPORTS" : "Other", defect == "documentId" ? [document] : [])
        ];
        Guid dossierId = Guid.NewGuid();
        Guid[] dossierIds = defect == "dossierId" ? [dossierId, dossierId] :
            defect == "emptyDossierId" ? [Guid.Empty] : [];
        Assert.Throws<ArgumentException>(() => KnowledgeIndex.Restore(Guid.NewGuid(), "research", "Research", "",
            folders, dossierIds));
    }
}

