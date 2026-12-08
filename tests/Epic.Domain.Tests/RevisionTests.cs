using System.Text;
using Epic.Primitives;
using Epic.Reviews.Domain;
using Epic.Reviews.Domain.Base;

namespace Epic.Domain.Tests;

/// <summary>
/// Verifies concern revisions preserve admitted bytes and reject invalid evidence directly.
/// </summary>
[Property("Requirement", "revision-fidelity")]
public sealed class RevisionTests
{
    private ConcernContentRevision Sut { get; } = Samples.Revision();

    [Test]
    public async Task Construction_AndReadback_DefensivelyCopyExactUtf8ReportBytes()
    {
        // Arrange
        var bytes = Encoding.UTF8.GetBytes("Exact report with accents: cafÃ©\r\nSecond line\r\n");
        var expected = bytes.ToArray();
        var revision = new ConcernContentRevision(new(Samples.Scope(), new("revision-a")), 1, Samples.Content(), bytes, "blocks");
        bytes[0] = (byte)'X';

        var result = revision.GetReportBytes();
        result[1] = (byte)'X';

        // Act
        var actual = revision.GetReportBytes();

        // Assert
        await Assert.That(actual).IsEquivalentTo(expected, CollectionOrdering.Matching);
        await Assert.That(revision.BlockMetadata).IsEqualTo("blocks");
        await Assert.That(revision.Digest.Length).IsEqualTo(64);
    }

    /// <summary>
    /// Rejects report bytes with lone line endings so admission preserves the reviewed original.
    /// </summary>
    [Test]
    [Arguments("lone\nline")]
    [Arguments("lone\rline")]
    [Arguments("ends\r")]
    public async Task Construction_LoneLineEnding_RejectsWithoutNormalizing(string report)
    {
        // Arrange

        // Act
        Func<ConcernContentRevision> act = () => Samples.Revision(report: report);

        // Assert
        await Assert.That(act).ThrowsExactly<InputRuleException>();
    }

    /// <summary>
    /// Rejects invalid report encoding, schema version or required revision fields.
    /// </summary>
    [Test]
    public async Task Construction_InvalidUtf8OrSchemaOrNullReference_IsRejected()
    {
        // Arrange
        var reference = new RevisionReference(Samples.Scope(), new("revision-a"));

        // Act
        Func<ConcernContentRevision> act = () => new ConcernContentRevision(reference, 1, Samples.Content(), [0xff]);

        // Assert
        await Assert.That(act).ThrowsExactly<InputRuleException>();
        await Assert.That(() => Samples.Revision(schema: 0)).ThrowsExactly<ArgumentOutOfRangeException>();
        await Assert.That(() => Samples.Revision(schema: -1)).ThrowsExactly<ArgumentOutOfRangeException>();
        await Assert.That(() => new ConcernContentRevision(null!, 1, Samples.Content(), [])).ThrowsExactly<ArgumentNullException>();
        await Assert.That(() => new ConcernContentRevision(reference, 1, null!, [])).ThrowsExactly<ArgumentNullException>();
        await Assert.That(() => new ConcernContentRevision(reference, 1, Samples.Content(), null!)).ThrowsExactly<ArgumentNullException>();
        await Assert.That(Samples.Revision(report: "").GetReportBytes()).IsEmpty();
    }

    [Test]
    public async Task HasSameContent_DifferentIdentities_CompareExactScopedEvidence()
    {
        // Arrange
        ConcernContentRevision first = Samples.Revision("revision-a");

        // Act
        ConcernContentRevision second = Samples.Revision("revision-b");

        // Assert
        await Assert.That(second.Reference).IsNotEqualTo(first.Reference);
        await Assert.That(second.Digest).IsEqualTo(first.Digest);
        await Assert.That(first.HasSameContent(second)).IsTrue();
        await Assert.That(first.HasSameContent(null)).IsFalse();
    }

    [Test]
    [Arguments("repository-b", "Concern", "Exact report\r\n", null, 1)]
    [Arguments("repository-a", "Different", "Exact report\r\n", null, 1)]
    [Arguments("repository-a", "Concern", "Other report\r\n", null, 1)]
    [Arguments("repository-a", "Concern", "Exact report\r\n", "", 1)]
    [Arguments("repository-a", "Concern", "Exact report\r\n", "blocks", 1)]
    [Arguments("repository-a", "Concern", "Exact report\r\n", null, 2)]
    public async Task HasSameContent_ChangedEnvelopeOrReport_DoesNotReuseContent(string repository, string title, string report, string? blocks, int schema)
    {
        // Arrange
        ConcernContentRevision first = Sut;
        ConcernContentRevision other = Samples.Revision("revision-b", repository, Samples.Content(title), report, blocks, schema);

        // Act
        var actual = first.HasSameContent(other);

        // Assert
        await Assert.That(actual).IsFalse();
        await Assert.That(other.Digest).IsNotEqualTo(first.Digest);
    }

    [Test]
    public async Task NullAndEmptyEvidenceInventories_RemainDifferentContent()
    {
        // Arrange
        ConcernContentRevision absent = Samples.Revision(content: Samples.Content());

        // Act
        ConcernContentRevision empty = Samples.Revision(content: Samples.Content(excerpts: new([]), citations: new([])));

        // Assert
        await Assert.That(absent.Content.CodeExcerpts).IsNull();
        await Assert.That(empty.Content.CodeExcerpts!).IsEmpty();
        await Assert.That(absent.HasSameContent(empty)).IsFalse();
        await Assert.That(empty.Digest).IsNotEqualTo(absent.Digest);
    }

    [Test]
    public async Task CanonicalEnvelopeVersionOne_MatchesTheIndependentDigestVector()
    {
        // Arrange

        // Act
        ConcernContentRevision revision = Sut;

        // Assert
        await Assert.That(revision.Digest).IsEqualTo("52291863fb79f51949a36daadc8e78e348ecd5fa551f87bc27c664781c1ab4b1");
    }

    [Test]
    public async Task EquivalentEvidenceBuiltSeparately_HasTheSameCanonicalDigest()
    {
        // Arrange
        ConcernContent Content() => Samples.Content(citations: new([
            new Citation("source", captures: new([new DocumentCapture("passage", "capture supplier")]))
        ]), reporter: new("reporter", "R", "external subject"),
            reproduction: new("plan", new([new ExecutionRun(ExecutionOutcome.Blocked, "run supplier", "output")])));
        ConcernContentRevision first = Samples.Revision(content: Content());

        // Act
        ConcernContentRevision other = Samples.Revision("other-id", content: Content());

        // Assert
        await Assert.That(other.Content).IsEqualTo(first.Content);
        await Assert.That(other.Digest).IsEqualTo(first.Digest);
        await Assert.That(first.HasSameContent(other)).IsTrue();
    }
}
