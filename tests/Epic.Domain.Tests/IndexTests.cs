using Epic.Index.Domain;
using Xunit;

namespace Epic.Domain.Tests;

[Trait("Requirement", "index-domain")]
public sealed class IndexTests
{
    private static readonly DateTimeOffset CapturedAt = new(2026, 11, 3, 9, 0, 0, TimeSpan.Zero);

    private static KnowledgeIndex CreateIndex() => new(Guid.NewGuid(), "research", "Research", "");

    [Fact]
    public void EditingStatement_PreservesWordingAndEvidencePinnedByMultipleRecordings()
    {
        Dossier dossier = CreateIndex().CreateDossier("Testing", "Research on test quality", "Use response-code checks.");
        const string passage = "  The test checks the response code.\r\n";
        var source = new SourceReference("Example report", "report.md", passage, CapturedAt,
            publication: "Research notes", publishedOn: new DateOnly(2026, 11, 2), passageLocation: "Results");
        var evidence = new List<SourceReference> { source };
        var first = Statement.Create(dossier, "The test checks the status.", evidence, CapturedAt);
        var second = Statement.Create(dossier, "The balance is unchecked.", [], CapturedAt);
        const string markdown = "Context.\r\n\r\nConclusion.";
        var embeds = new List<StatementEmbed> { new(first.CurrentRevision, 10), new(second.CurrentRevision, 10) };
        var recording = Recording.Create(dossier, "Review", markdown, CapturedAt, embeds);
        var other = Recording.Create(dossier, "Summary", "", CapturedAt, [new(first.CurrentRevision, 0)]);

        evidence.Clear();
        embeds.Clear();
        Statement revised = first.Revise("The test only checks the status.", [], CapturedAt.AddMinutes(1));

        Assert.Equal(first.Id, revised.Id);
        Assert.Equal(CapturedAt, revised.CreatedAt);
        Assert.NotEqual(first.CurrentRevision.RevisionId, revised.CurrentRevision.RevisionId);
        Assert.Equal(markdown, recording.CurrentRevision.Content);
        Assert.Equal(new[] { first.Id, second.Id }, recording.CurrentRevision.StatementEmbeds.Select(embed => embed.StatementId));
        Guid pinnedId = recording.CurrentRevision.StatementEmbeds[0].RevisionId;
        Assert.Equal(pinnedId, Assert.Single(other.CurrentRevision.StatementEmbeds).RevisionId);
        StatementRevision pinned = Assert.Single(revised.Revisions, revision => revision.RevisionId == pinnedId);
        Assert.Equal("The test checks the status.", pinned.Content);
        Assert.Equal(passage, Assert.Single(pinned.SourceReferences).ExactPassage);
    }

    [Fact]
    public void CountingRecords_UsesDistinctRecordingIdentitiesWithinDossier()
    {
        Dossier dossier = CreateIndex().CreateDossier("Testing", "", "Check response codes.");
        Dossier otherDossier = CreateIndex().CreateDossier("Billing", "", "Review billing evidence.");
        var recording = Recording.Create(dossier, "Draft", "", CapturedAt);
        Recording revised = recording.Revise("Review", "New prose.", CapturedAt.AddMinutes(1), []);
        var unrelated = Recording.Create(otherDossier, "Draft", "", CapturedAt);

        Assert.Equal(recording.Id, revised.Id);
        Assert.Equal(recording.CreatedAt, revised.CreatedAt);
        Assert.Equal(2, revised.Revisions.Count);
        Assert.NotEqual(recording.CurrentRevision.RevisionId, revised.CurrentRevision.RevisionId);
        Assert.Equal(1, dossier.Edit("Test quality", "", "Review revised guidance.").CountRecordings([recording, revised, unrelated]));
    }

    [Theory]
    [InlineData("abc", 4)]
    [InlineData("a\r\nb", 2)]
    [InlineData("\uD83D\uDE00", 1)]
    public void Recording_RejectsOffsetsThatDoNotPreserveMarkdown(string markdown, int offset)
    {
        Dossier dossier = CreateIndex().CreateDossier("Testing", "", "Check response codes.");
        var statement = Statement.Create(dossier, "Claim", [], CapturedAt);

        Assert.Throws<ArgumentException>(() =>
            Recording.Create(dossier, "Draft", markdown, CapturedAt, [new(statement.CurrentRevision, offset)]));
    }

    [Fact]
    public void Recording_RejectsCrossDossierAndOutOfOrderEmbeds()
    {
        Dossier dossier = CreateIndex().CreateDossier("Testing", "", "Check response codes.");
        var local = Statement.Create(dossier, "Claim", [], CapturedAt);
        var foreign = Statement.Create(CreateIndex().CreateDossier("Billing", "", "Review billing evidence."), "Claim", [], CapturedAt);

        Assert.Throws<ArgumentException>(() =>
            Recording.Create(dossier, "Draft", "abc", CapturedAt, [new(foreign.CurrentRevision, 0)]));
        Assert.Throws<ArgumentException>(() =>
            Recording.Create(dossier, "Draft", "abc", CapturedAt, [new(local.CurrentRevision, 2), new(local.CurrentRevision, 1)]));
    }
}
