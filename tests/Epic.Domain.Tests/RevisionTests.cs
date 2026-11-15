using System.Text;
using Epic.Reviews.Domain;
using Epic.Reviews.Domain.Base;
using Xunit;

namespace Epic.Domain.Tests;

[Trait("Requirement", "revision-fidelity")]
public sealed class RevisionTests
{
    [Fact]
    public void Construction_AndReadback_DefensivelyCopyExactUtf8ReportBytes()
    {
        var bytes = Encoding.UTF8.GetBytes("Exact report with accents: cafÃ©\r\nSecond line\r\n");
        var expected = bytes.ToArray();
        var revision = new ConcernContentRevision(new(Samples.Scope(), new("revision-a")), 1, Samples.Content(), bytes, "blocks");
        bytes[0] = (byte)'X';

        var result = revision.GetReportBytes();
        result[1] = (byte)'X';

        Assert.Equal(expected, revision.GetReportBytes());
        Assert.Equal("blocks", revision.BlockMetadata);
        Assert.Equal(64, revision.Digest.Length);
    }

    [Theory]
    [InlineData("lone\nline")]
    [InlineData("lone\rline")]
    [InlineData("ends\r")]
    public void Construction_LoneLineEnding_RejectsWithoutNormalizing(string report)
    {
        Assert.Throws<ArgumentException>(() => Samples.Revision(report: report));
    }

    [Fact]
    public void Construction_InvalidUtf8OrSchemaOrNullReference_IsRejected()
    {
        var reference = new RevisionReference(Samples.Scope(), new("revision-a"));
        Assert.Throws<ArgumentException>(() => new ConcernContentRevision(reference, 1, Samples.Content(), [0xff]));
        Assert.Throws<ArgumentOutOfRangeException>(() => Samples.Revision(schema: 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => Samples.Revision(schema: -1));
        Assert.Throws<ArgumentNullException>(() => new ConcernContentRevision(null!, 1, Samples.Content(), []));
        Assert.Throws<ArgumentNullException>(() => new ConcernContentRevision(reference, 1, null!, []));
        Assert.Throws<ArgumentNullException>(() => new ConcernContentRevision(reference, 1, Samples.Content(), null!));
        Assert.Empty(Samples.Revision(report: "").GetReportBytes());
    }

    [Fact]
    public void HasSameContent_DifferentIdentities_CompareExactScopedEvidence()
    {
        ConcernContentRevision first = Samples.Revision("revision-a");
        ConcernContentRevision second = Samples.Revision("revision-b");

        Assert.NotEqual(first.Reference, second.Reference);
        Assert.Equal(first.Digest, second.Digest);
        Assert.True(first.HasSameContent(second));
        Assert.False(first.HasSameContent(null));
    }

    [Theory]
    [InlineData("repository-b", "Concern", "Exact report\r\n", null, 1)]
    [InlineData("repository-a", "Different", "Exact report\r\n", null, 1)]
    [InlineData("repository-a", "Concern", "Other report\r\n", null, 1)]
    [InlineData("repository-a", "Concern", "Exact report\r\n", "", 1)]
    [InlineData("repository-a", "Concern", "Exact report\r\n", "blocks", 1)]
    [InlineData("repository-a", "Concern", "Exact report\r\n", null, 2)]
    public void HasSameContent_ChangedEnvelopeOrReport_DoesNotReuseContent(string repository, string title, string report, string? blocks, int schema)
    {
        ConcernContentRevision first = Samples.Revision();
        ConcernContentRevision other = Samples.Revision("revision-b", repository, Samples.Content(title), report, blocks, schema);

        Assert.False(first.HasSameContent(other));
        Assert.NotEqual(first.Digest, other.Digest);
    }

    [Fact]
    public void NullAndEmptyEvidenceInventories_RemainDifferentContent()
    {
        ConcernContentRevision absent = Samples.Revision(content: Samples.Content());
        ConcernContentRevision empty = Samples.Revision(content: Samples.Content(excerpts: new([]), citations: new([])));

        Assert.Null(absent.Content.CodeExcerpts);
        Assert.Empty(empty.Content.CodeExcerpts!);
        Assert.False(absent.HasSameContent(empty));
        Assert.NotEqual(absent.Digest, empty.Digest);
    }

    [Fact]
    public void CanonicalEnvelopeVersionOne_MatchesTheIndependentDigestVector()
    {
        ConcernContentRevision revision = Samples.Revision();

        Assert.Equal("52291863fb79f51949a36daadc8e78e348ecd5fa551f87bc27c664781c1ab4b1", revision.Digest);
    }

    [Fact]
    public void EquivalentEvidenceBuiltSeparately_HasTheSameCanonicalDigest()
    {
        ConcernContent Content() => Samples.Content(citations: new([
            new Citation("source", captures: new([new DocumentCapture("passage", "capture supplier")]))
        ]), reporter: new("reporter", "R", "external subject"),
            reproduction: new("plan", new([new ExecutionRun(ExecutionOutcome.Blocked, "run supplier", "output")])));
        ConcernContentRevision first = Samples.Revision(content: Content());
        ConcernContentRevision other = Samples.Revision("other-id", content: Content());

        Assert.Equal(first.Content, other.Content);
        Assert.Equal(first.Digest, other.Digest);
        Assert.True(first.HasSameContent(other));
    }
}
