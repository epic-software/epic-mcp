using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Epic.Reviews.Domain;
using Epic.Reviews.Domain.Base;
using Epic.Reviews.Domain.Code;
using Epic.Reviews.Domain.Verification;

namespace Epic.Domain.Tests;

/// <summary>
/// Pins canonical envelope version 1 byte for byte so a domain refactor cannot silently invalidate stored digests.
/// </summary>
[Property("Requirement", "revision-fidelity")]
public sealed class CanonicalEnvelopeTests
{
    private ConcernContentRevision Sut { get; } = FullRevision();

    private const string RepositoryKey = "repo-ü";
    private const string BlockMetadata = "{\"blocks\":[1,2]}";
    private const int SchemaVersion = 7;
    private static readonly byte[] s_report = Encoding.UTF8.GetBytes("Report ☃ café\r\nSecond <line> & 'more' + tail\r\n");

    /// <summary>
    /// The frozen vector for a revision that exercises every evidence type with non-ASCII and HTML-sensitive characters.
    /// </summary>
    [Test]
    public async Task CanonicalEnvelopeVersionOne_FullEvidenceGraph_MatchesTheFrozenDigestVector()
    {
        // Arrange

        // Act
        ConcernContentRevision revision = Sut;

        // Assert
        await Assert.That(revision.Digest).IsEqualTo("5628a0933807d17e4268889624004d0ad8680e36859d932ce427df2d879b1132");
    }

    /// <summary>
    /// Digests produced before the explicit writer existed were reflection-serialized; the explicit writer must reproduce those bytes exactly.
    /// </summary>
    [Test]
    public async Task CanonicalEnvelopeVersionOne_FullEvidenceGraph_MatchesTheReflectionSerializedDigest()
    {
        // Arrange
        ConcernContentRevision revision = Sut;

        // Act
        var envelope = JsonSerializer.SerializeToUtf8Bytes(new
        {
            EnvelopeVersion = 1,
            SchemaVersion,
            RepositoryKey,
            Content = revision.Content,
            BlockMetadata
        });

        // Assert
        await Assert.That(revision.Digest).IsEqualTo(Digest(envelope, s_report));
    }

    /// <summary>
    /// Null and absent optional evidence must keep distinct envelopes in the explicit writer, as they did under reflection.
    /// </summary>
    [Test]
    public async Task CanonicalEnvelopeVersionOne_MinimalContent_MatchesTheReflectionSerializedDigest()
    {
        // Arrange
        ConcernContentRevision revision = Samples.Revision(content: Samples.Content(), report: "", blocks: null);

        // Act
        var envelope = JsonSerializer.SerializeToUtf8Bytes(new
        {
            EnvelopeVersion = 1,
            SchemaVersion = 1,
            RepositoryKey = "repository-a",
            Content = revision.Content,
            BlockMetadata = (string?)null
        });

        // Assert
        await Assert.That(revision.Digest).IsEqualTo(Digest(envelope, []));
    }

    private static ConcernContentRevision FullRevision() =>
        new(new(new(new(RepositoryKey)), new("revision-full")), SchemaVersion, FullContent(), s_report, BlockMetadata);

    private static ConcernContent FullContent()
    {
        var repository = new RepositoryKey(RepositoryKey);
        var cited = new CodeReference(repository, "abc123", "src/Ünïcode & <path>.cs", new LineRange("10-20"));
        var plain = new CodeReference(repository, "abc123", "src/other.cs");
        return new(
            "Titel: café <b> & 'quotes' + plus",
            "Beschrijving ☃ with \"double quotes\" and a backslash \\",
            new Severity("High"),
            new Reporter("Rémy", null, "subject@example.test"),
            new([new CodeExcerpt(cited, "var x = a < b && c > d; // 'quote' + plus", "excerpt-1"), new CodeExcerpt(plain, "plain text")]),
            new("Claim <assessed>"),
            new([new ChainOfEventsStep("Step one cites", "excerpt-1"), new ChainOfEventsStep("Step two")]),
            new("Plan ☃",
                new([new ExecutionRun(ExecutionOutcome.Blocked, "runner", "output <&>"), new ExecutionRun(ExecutionOutcome.NotRun)]),
                new([new VerificationObservation(new("obs-1"), new(new(repository), new("revision-a")),
                    new SourcePin(repository, "abc123", plain), new("Reproduced"),
                    new DateTimeOffset(2026, 11, 2, 10, 15, 0, TimeSpan.FromHours(1)), null, "authority", "preconditions", "scope")])),
            new([new Citation("https://example.test/doc?a=1&b=2", "desc 'x'",
                new([new DocumentCapture("passage ü", "capturer"), new DocumentCapture("passage 2")])), new Citation("reference only")]));
    }

    private static string Digest(byte[] envelope, byte[] report)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        Span<byte> length = stackalloc byte[4];
        BinaryPrimitives.WriteInt32BigEndian(length, envelope.Length);
        hash.AppendData(length);
        hash.AppendData(envelope);
        BinaryPrimitives.WriteInt32BigEndian(length, report.Length);
        hash.AppendData(length);
        hash.AppendData(report);
        return Convert.ToHexStringLower(hash.GetHashAndReset());
    }
}
