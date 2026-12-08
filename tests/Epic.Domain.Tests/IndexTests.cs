using Epic.Index.Domain;
using Epic.Primitives;

namespace Epic.Domain.Tests;

/// <summary>
/// Checks Index document, page and statement rules using in-memory domain objects.
/// </summary>
[Property("Requirement", "index-domain")]
public sealed class IndexTests
{
    private KnowledgeIndex Sut { get; } = CreateIndex();

    private static readonly DateTimeOffset CapturedAt = new(2026, 11, 3, 9, 0, 0, TimeSpan.Zero);

    private static KnowledgeIndex CreateIndex() => new(Guid.NewGuid(), "research", "Research", "");

    [Test]
    public async Task Composition_PreservesWordingAndEvidencePinnedByMultiplePagesAcrossRevisions()
    {
        // Arrange
        Dossier dossier = Sut.CreateDossier("Testing", "Research on test quality", "Use response-code checks.");
        const string passage = "  The test checks the response code.\r\n";
        var source = new SourceReference("Example report", "report.md", passage, CapturedAt,
            publication: "Research notes", publishedOn: new DateOnly(2026, 11, 2), passageLocation: "Results");
        var evidence = new List<SourceReference> { source };
        var first = new StatementRevision(dossier.Id, Guid.NewGuid(), "The test checks the status.", evidence, CapturedAt);
        var second = new StatementRevision(dossier.Id, Guid.NewGuid(), "The balance is unchecked.", [], CapturedAt);
        const string markdown = "Context.\r\n\r\nConclusion.";
        var embeds = new List<StatementPlacement> { new(first.RevisionId, 10), new(second.RevisionId, 10) };
        var main = new DossierPage(Guid.NewGuid(), "Review", markdown, embeds);
        var other = new DossierPage(Guid.NewGuid(), "Summary", "", [new(first.RevisionId, 0)]);
        DossierRevision saved = dossier.Compose(Guid.NewGuid(), null, main, [new(other)], [], [first, second], CapturedAt);

        evidence.Clear();
        embeds.Clear();
        var updated = new StatementRevision(dossier.Id, first.StatementId, "The test only checks the status.", [], CapturedAt.AddMinutes(1));
        var revisedMain = new DossierPage(main.Id, main.Title, markdown, [new(updated.RevisionId, 10), new(second.RevisionId, 10)]);
        var revisedOther = new DossierPage(other.Id, other.Title, "", [new(updated.RevisionId, 0)]);

        // Act
        DossierRevision revised = dossier.Compose(Guid.NewGuid(), saved.RevisionId, revisedMain, [new(revisedOther)], [],
            [updated, second], CapturedAt.AddMinutes(1));

        // Assert
        await Assert.That(updated.StatementId).IsEqualTo(first.StatementId);
        await Assert.That(updated.RevisionId).IsNotEqualTo(first.RevisionId);
        await Assert.That(revised.ExpectedRevisionId).IsEqualTo(saved.RevisionId);
        await Assert.That(saved.MainPage.Content).IsEqualTo(markdown);
        await Assert.That(saved.MainPage.StatementEmbeds.Select(embed => embed.RevisionId)).IsEquivalentTo(new[] { first.RevisionId, second.RevisionId }, CollectionOrdering.Matching);
        Guid pinnedId = saved.MainPage.StatementEmbeds[0].RevisionId;
        await Assert.That(((saved.Subpages.Single()).Page.StatementEmbeds.Single()).RevisionId).IsEqualTo(pinnedId);
        StatementRevision pinned = await Assert.That(saved.Statements.Where(revision => revision.RevisionId == pinnedId)).HasSingleItem();
        await Assert.That(pinned.CreatedAt).IsEqualTo(CapturedAt);
        await Assert.That(pinned.Content).IsEqualTo("The test checks the status.");
        await Assert.That(pinned.SourceReferences.Single()).IsEqualTo(source);
        await Assert.That((pinned.SourceReferences.Single()).ExactPassage).IsEqualTo(passage);
        await Assert.That(revised.MainPage.StatementEmbeds[0].RevisionId).IsEqualTo(updated.RevisionId);
        await Assert.That(((revised.Subpages.Single()).Page.StatementEmbeds.Single()).RevisionId).IsEqualTo(updated.RevisionId);
        await Assert.That((revised.Statements.Where(revision => revision.StatementId == first.StatementId).Single()).Content).IsEqualTo("The test only checks the status.");
    }

    /// <summary>
    /// Rejects page embeds whose offsets disagree with the Markdown reading order.
    /// </summary>
    [Test]
    public async Task PageAdmission_RejectsOutOfOrderPlacements()
    {
        // Arrange

        // Act
        Func<DossierPage> act = () =>
            new DossierPage(Guid.NewGuid(), "Draft", "abc", [new(Guid.NewGuid(), 2), new(Guid.NewGuid(), 1)]);

        // Assert
        await Assert.That(act).ThrowsExactly<InputRuleException>();
    }
}
