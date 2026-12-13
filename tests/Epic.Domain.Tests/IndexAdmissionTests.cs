using Epic.Index.Domain;

namespace Epic.Domain.Tests;

/// <summary>
/// Checks Index aggregate admission and rehydration using in-memory compositions.
/// </summary>
[Property("Requirement", "index-domain")]
[Property("Requirement", "knowledge-index")]
public sealed class IndexAdmissionTests
{
    private Dossier Sut { get; } = Dossier.Create(Guid.NewGuid(), "Dossier", "", "Summary");

    private static readonly DateTimeOffset CapturedAt = new(2026, 11, 3, 9, 0, 0, TimeSpan.Zero);

    /// <summary>
    /// Rejects an empty dossier, statement or revision identity before admitting a statement.
    /// </summary>
    [Test]
    [Arguments("dossierId")]
    [Arguments("statementId")]
    [Arguments("revisionId")]
    public async Task StatementRevision_RejectsEmptyIdentitiesAtConstruction(string field)
    {
        // Arrange

        // Act
        Func<StatementRevision> act = () => new StatementRevision(
            field == "dossierId" ? Guid.Empty : Guid.NewGuid(),
            field == "statementId" ? Guid.Empty : Guid.NewGuid(), "Claim", [], CapturedAt,
            field == "revisionId" ? Guid.Empty : Guid.NewGuid());

        // Assert
        IndexRuleException error = (await Assert.That(act).ThrowsExactly<IndexRuleException>())!;
        await Assert.That(error.Member).IsEqualTo(field);
    }

    /// <summary>
    /// Requires a nonblank executive summary and identifies its parameter when a null value is supplied.
    /// </summary>
    [Test]
    public async Task Dossier_RejectsNullSummaryWithThePublicParameterName()
    {
        // Arrange

        // Act
        Dossier dossier = Sut;

        // Assert
        await Assert.That(((await Assert.That(() =>
            dossier.Edit("Dossier", "", null!)).ThrowsExactly<ArgumentNullException>())!).ParamName).IsEqualTo("executiveSummary");
        await Assert.That(((await Assert.That(() =>
            Dossier.Create(Guid.NewGuid(), "Dossier", "", null!)).ThrowsExactly<ArgumentNullException>())!).ParamName).IsEqualTo("executiveSummary");
        await Assert.That(((await Assert.That(() =>
            dossier.Edit("Dossier", "", " ")).ThrowsExactly<IndexRuleException>())!).Message).Contains("executive summary is required");
    }

    /// <summary>
    /// States a blank required string as an Index rule that names the member, in the message and on the exception.
    /// </summary>
    [Test]
    [Arguments("title")]
    [Arguments("locator")]
    [Arguments("exactPassage")]
    public async Task SourceReference_BlankRequiredText_NamesTheMemberInTheRule(string member)
    {
        // Arrange

        // Act
        Func<SourceReference> act = () => new SourceReference(
            member == "title" ? " " : "Report", member == "locator" ? "" : "report.md", member == "exactPassage" ? null! : "Passage", CapturedAt);

        // Assert
        IndexRuleException error = (await Assert.That(act).ThrowsExactly<IndexRuleException>())!;
        await Assert.That(error.Message).IsEqualTo($"Supply nonblank text for '{member}'.");
        await Assert.That(error.Member).IsEqualTo(member);
    }

    [Test]
    public async Task SourceReference_RetainsTheValidatedIdentityAndExactPassage()
    {
        // Arrange
        var identity = new DocumentId("abcdefgh");

        // Act
        var source = new SourceReference("Report", "report.md", "  Exact\r\n", CapturedAt, documentId: identity);

        // Assert
        await Assert.That(source.DocumentId).IsSameReferenceAs(identity);
        await Assert.That(source.ExactPassage).IsEqualTo("  Exact\r\n");
    }

    [Test]
    public async Task Composition_FreezesEvidenceNavigationAndCanonicalSourceOrder()
    {
        // Arrange
        var dossier = Dossier.Create(Guid.NewGuid(), "Dossier", "", "  Summary  ");
        DocumentId[] sourceIds = [new("abcdefgj"), new("abcdefgh")];
        var source = new SourceReference("Report", "report.md", "Passage", CapturedAt, documentId: sourceIds[0]);
        StatementRevision[] statements = [new(dossier.Id, Guid.NewGuid(), "Claim", [source], CapturedAt)];
        StatementPlacement[] placements = [new(statements[0].RevisionId, 0)];
        var main = new DossierPage(Guid.NewGuid(), " Main ", "A\r\nB\nC\r", placements);
        var child = new DossierPage(Guid.NewGuid(), " Child ", "");
        DossierPageLink[] links = [new(child, " Read next ", main.Id)];
        var revisionId = Guid.NewGuid();
        DossierRevision saved = dossier.Compose(revisionId, null, main, links, sourceIds, statements, CapturedAt);
        placements[0] = new(Guid.NewGuid(), 0);
        links[0] = new(new DossierPage(Guid.NewGuid(), "Replacement", ""));
        statements[0] = new(dossier.Id, Guid.NewGuid(), "Replacement", [], CapturedAt);

        // Act
        sourceIds[0] = new("abcdefgk");

        // Assert
        await Assert.That(saved.RevisionId).IsEqualTo(revisionId);
        await Assert.That(saved.CreatedAt).IsEqualTo(CapturedAt);
        await Assert.That(saved.Dossier.ExecutiveSummary).IsEqualTo("Summary");
        await Assert.That(saved.MainPage.Title).IsEqualTo("Main");
        await Assert.That(saved.MainPage.Content).IsEqualTo("A\r\nB\nC\r");
        await Assert.That(saved.SourceIds.Select(id => id.Value)).IsEquivalentTo(new[] { "abcdefgh", "abcdefgj" }, CollectionOrdering.Matching);
        DossierPageLink link = await Assert.That(saved.Subpages).HasSingleItem();
        await Assert.That(link.Page.Id).IsEqualTo(child.Id);
        await Assert.That(link.WhenToRead).IsEqualTo("Read next");
        await Assert.That(link.ParentPageId).IsNull();
        await Assert.That((saved.MainPage.StatementEmbeds.Single()).RevisionId).IsEqualTo((await Assert.That(saved.Statements).HasSingleItem()).RevisionId);
    }

    /// <summary>
    /// Rejects dossier compositions whose pages, statements or cited uploads disagree.
    /// </summary>
    [Test]
    [Arguments("revision")]
    [Arguments("baseline")]
    [Arguments("duplicatePage")]
    [Arguments("duplicateStatement")]
    [Arguments("foreignStatement")]
    [Arguments("missingStatement")]
    [Arguments("unusedStatement")]
    [Arguments("duplicateSource")]
    [Arguments("unattachedSource")]
    [Arguments("nullLink")]
    [Arguments("nullStatement")]
    [Arguments("nullSource")]
    public async Task Composition_RejectsInconsistentMembership(string defect)
    {
        // Arrange
        Dossier dossier = Sut;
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

        // Act
        Func<DossierRevision> act = () => dossier.Compose(
            defect == "revision" ? Guid.Empty : Guid.NewGuid(),
            defect == "baseline" ? Guid.Empty : null, main, links, sources, statements, CapturedAt);

        // Assert
        await Assert.That(act).ThrowsExactly<IndexRuleException>();
    }

    /// <summary>
    /// Bounds what the statements add to one page, counting a statement each time it is placed. The same statements on
    /// two pages count for each page alone.
    /// </summary>
    [Test]
    [Arguments(DossierPage.MaximumPlacedText / 4, 4, true)]
    [Arguments((DossierPage.MaximumPlacedText / 4) + 1, 4, false)]
    [Arguments(DossierPage.MaximumPlacedText + 1, 1, false)]
    public async Task Composition_BoundsTheTextThatStatementsAddToAPage(int length, int placements, bool admitted)
    {
        // Arrange
        Dossier dossier = Sut;
        var statement = new StatementRevision(dossier.Id, Guid.NewGuid(), new string('x', length), [], CapturedAt);
        StatementPlacement[] placed = [.. Enumerable.Repeat(new StatementPlacement(statement.RevisionId, 0), placements)];
        var main = new DossierPage(Guid.NewGuid(), "Main", "Body", placed);
        var other = new DossierPage(Guid.NewGuid(), "Other", "Body", placed);

        // Act
        Func<DossierRevision> act = () => dossier.Compose(Guid.NewGuid(), null, main, [new(other)], [], [statement], CapturedAt);

        // Assert
        if (admitted)
        {
            await Assert.That(act().Statements.Length).IsEqualTo(1);
            return;
        }

        await Assert.That((await Assert.That(act).ThrowsExactly<IndexRuleException>())!.Message).Contains("may add at most 524288 characters");
    }

    /// <summary>
    /// Rejects orphaned, cyclic or otherwise invalid dossier subpage hierarchies.
    /// </summary>
    [Test]
    [Arguments("missing")]
    [Arguments("self")]
    [Arguments("cycle")]
    public async Task Composition_RejectsInvalidParentMaps(string defect)
    {
        // Arrange
        Dossier dossier = Sut;
        var main = new DossierPage(Guid.NewGuid(), "Main", "");
        var first = new DossierPage(Guid.NewGuid(), "First", "");
        var second = new DossierPage(Guid.NewGuid(), "Second", "");
        Guid parent = defect == "missing" ? Guid.NewGuid() : defect == "self" ? first.Id : second.Id;
        DossierPageLink[] links = [new(first, parentPageId: parent), new(second, parentPageId: first.Id)];

        // Act
        Func<DossierRevision> act = () => dossier.Compose(Guid.NewGuid(), null, main, links, [], [], CapturedAt);

        // Assert
        await Assert.That(act).ThrowsExactly<IndexRuleException>();
    }

    /// <summary>
    /// Rejects embed offsets outside the Markdown or inside a character or line ending.
    /// </summary>
    [Test]
    [Arguments("abc", 4)]
    [Arguments("a\r\nb", 2)]
    [Arguments("\uD83D\uDE00", 1)]
    public async Task PageAdmission_RejectsOffsetsThatSplitOrExceedMarkdown(string content, int offset)
    {
        // Arrange

        // Act
        Func<DossierPage> act = () => new DossierPage(Guid.NewGuid(), "Page", content,
            [new StatementPlacement(Guid.NewGuid(), offset)]);

        // Assert
        await Assert.That(act).ThrowsExactly<IndexRuleException>();
    }

    /// <summary>
    /// Preserves restored dossier and document membership without sharing mutable folders.
    /// </summary>
    [Test]
    public async Task Restoration_PreservesMembershipWithoutSharingMutableFolders()
    {
        // Arrange
        var original = new KnowledgeIndex(Guid.NewGuid(), "research", "Research", "");
        Folder folder = original.CreateFolder("Reports");
        Dossier dossier = original.CreateDossier("Dossier", "", "Summary");
        MarkdownDocument document = original.RegisterDocument(folder.Id, new("abcdefgh"), "Report.md", 0);
        var restored = KnowledgeIndex.Restore(original.WorkspaceId, original.ShortKey, original.Title,
            original.Description, original.Folders, original.DossierIds);

        // Act
        Guid actual = (restored.Folders.Single()).Id;

        // Assert
        await Assert.That(actual).IsEqualTo(folder.Id);
        await Assert.That(((restored.Folders.Single()).Documents.Single()).Id).IsEqualTo(document.Id);
        await Assert.That(restored.DossierIds.Single()).IsEqualTo(dossier.Id);
        await Assert.That(() => restored.CreateFolder("REPORTS")).ThrowsExactly<IndexConflictException>();
        await Assert.That(restored.TryRegisterDocument(folder.Id, document.Id, "Other.md", 0)).IsNull();
        await Assert.That(((await Assert.That(() =>
            restored.RegisterDocument(Guid.NewGuid(), new("abcdefgj"), "Other.md", 0)).ThrowsExactly<IndexRuleException>())!).Message).Contains("Choose a folder");
        await Assert.That(() => restored.RegisterDocument(folder.Id, new("abcdefgj"), "REPORT.MD", 0)).ThrowsExactly<IndexConflictException>();
        restored.RegisterDocument(folder.Id, new("abcdefgj"), "Other.md", 0);
        await Assert.That(folder.Documents).HasSingleItem();
        await Assert.That((restored.Folders.Single()).Documents.Count).IsEqualTo(2);
    }

    /// <summary>
    /// Rejects invalid retained index membership during restoration.
    /// </summary>
    [Test]
    [Arguments("folderId")]
    [Arguments("folderName")]
    [Arguments("documentId")]
    [Arguments("dossierId")]
    [Arguments("emptyDossierId")]
    public async Task Restoration_RejectsInconsistentRetainedMembership(string defect)
    {
        // Arrange
        var firstId = Guid.NewGuid();
        var document = MarkdownDocument.Create(new("abcdefgh"), "Report.md", 0);
        Folder[] folders =
        [
            Folder.Restore(firstId, "Reports", [document]),
            Folder.Restore(defect == "folderId" ? firstId : Guid.NewGuid(),
                defect == "folderName" ? "REPORTS" : "Other", defect == "documentId" ? [document] : [])
        ];
        var dossierId = Guid.NewGuid();
        Guid[] dossierIds = defect == "dossierId" ? [dossierId, dossierId] :
            defect == "emptyDossierId" ? [Guid.Empty] : [];

        // Act
        Func<KnowledgeIndex> act = () => KnowledgeIndex.Restore(Guid.NewGuid(), "research", "Research", "",
            folders, dossierIds);

        // Assert
        await Assert.That(act).ThrowsExactly<IndexRuleException>();
    }
}

