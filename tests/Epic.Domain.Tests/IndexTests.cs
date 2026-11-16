using Epic.Index.Domain;
using Xunit;

namespace Epic.Domain.Tests;

[Trait("Requirement", "index-domain")]
public sealed class IndexTests
{
    private static readonly DateTimeOffset CapturedAt = new(2026, 11, 3, 9, 0, 0, TimeSpan.Zero);

    private static KnowledgeIndex CreateIndex() => new(Guid.NewGuid(), "research", "Research", "");

    [Fact]
    public void Composition_PreservesWordingAndEvidencePinnedByMultiplePagesAcrossRevisions()
    {
        Dossier dossier = CreateIndex().CreateDossier("Testing", "Research on test quality", "Use response-code checks.");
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
        DossierRevision revised = dossier.Compose(Guid.NewGuid(), saved.RevisionId, revisedMain, [new(revisedOther)], [],
            [updated, second], CapturedAt.AddMinutes(1));

        Assert.Equal(first.StatementId, updated.StatementId);
        Assert.NotEqual(first.RevisionId, updated.RevisionId);
        Assert.Equal(saved.RevisionId, revised.ExpectedRevisionId);
        Assert.Equal(markdown, saved.MainPage.Content);
        Assert.Equal(new[] { first.RevisionId, second.RevisionId }, saved.MainPage.StatementEmbeds.Select(embed => embed.RevisionId));
        Guid pinnedId = saved.MainPage.StatementEmbeds[0].RevisionId;
        Assert.Equal(pinnedId, Assert.Single(Assert.Single(saved.Subpages).Page.StatementEmbeds).RevisionId);
        StatementRevision pinned = Assert.Single(saved.Statements, revision => revision.RevisionId == pinnedId);
        Assert.Equal(CapturedAt, pinned.CreatedAt);
        Assert.Equal("The test checks the status.", pinned.Content);
        Assert.Equal(source, Assert.Single(pinned.SourceReferences));
        Assert.Equal(passage, Assert.Single(pinned.SourceReferences).ExactPassage);
        Assert.Equal(updated.RevisionId, revised.MainPage.StatementEmbeds[0].RevisionId);
        Assert.Equal(updated.RevisionId, Assert.Single(Assert.Single(revised.Subpages).Page.StatementEmbeds).RevisionId);
        Assert.Equal("The test only checks the status.", Assert.Single(revised.Statements, revision => revision.StatementId == first.StatementId).Content);
    }

    [Fact]
    public void PageAdmission_RejectsOutOfOrderPlacements() =>
        Assert.Throws<ArgumentException>(() =>
            new DossierPage(Guid.NewGuid(), "Draft", "abc", [new(Guid.NewGuid(), 2), new(Guid.NewGuid(), 1)]));
}
